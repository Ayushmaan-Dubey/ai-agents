using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

// Tool calling. This is what makes an agent an agent.
//
//   1. We tell Claude its job and give it a list of actions (tools).
//   2. Claude picks one or more actions.
//   3. Our code does them in the 3D room and sends back what happened.
//   4. Claude looks at the result and picks its next action. Repeat until it's finished.
//
// This file knows nothing about rooms or clutter, so any agent can use it.
public class AgentBrain
{
    public class Tool { public string name, description, inputs; } // inputs: the JSON for its properties
    public class Call { public string id, name; public Dictionary<string, object> input; }
    public class Result
    {
        public string text = "";
        public bool error;                 // tells Claude it didn't work, so it can try something else
        public bool finished;              // the job is done, stop here
        public Texture2D photo;            // a picture for Claude to look at
    }

    public string model = "claude-sonnet-5-6";
    public string effort = "low";          // low = faster. medium = more careful
    public int maxTurns = 14;              // never loops forever
    public string name = "Agent";
    public Action onThinking;

    public bool Finished { get; private set; }
    public bool Failed { get; private set; }
    public int Turns { get; private set; }
    public double Dollars { get; private set; } // rough cost, at Claude Sonnet 5.6 prices

    readonly List<string> messages = new List<string>(); // only ever added to, never changed

    // CHANGED: for agents you can talk to. A reply without an action is something it says to you.
    public bool canChat;
    public string Said { get; private set; }
    readonly List<string> unsent = new List<string>(); // results that go along with your next question
    string key, front;
    Func<Call, Result, IEnumerator> act;

    public static string Photo(Texture2D photo)
    {
        return "{\"type\":\"image\",\"source\":{\"type\":\"base64\",\"media_type\":\"image/jpeg\",\"data\":\""
             + Convert.ToBase64String(photo.EncodeToJPG(85)) + "\"}}";
    }
    public static string Words(string text) { return "{\"type\":\"text\",\"text\":" + Json.Quote(text) + "}"; }

    public void Setup(string key, string job, List<Tool> tools, Func<Call, Result, IEnumerator> act)
    {
        this.key = key;
        this.act = act;
        front = "{\"model\":" + Json.Quote(model) + ",\"max_tokens\":16000"
                     + ",\"cache_control\":{\"type\":\"ephemeral\"}" // old turns cost much less
                     + ",\"output_config\":{\"effort\":" + Json.Quote(effort) + "}"
                     + ",\"system\":" + Json.Quote(job) + ",\"tools\":[" + string.Join(",", tools.ConvertAll(ToJson)) + "]"
                     + ",\"messages\":[";
    }

    // act: does one action in the room and fills in the result.
    public IEnumerator Run(string key, string job, List<string> start, List<Tool> tools, Func<Call, Result, IEnumerator> act)
    {
        Setup(key, job, tools, act);
        yield return Ask(start);
    }

    // CHANGED: can be called again and again. It remembers everything said before.
    public IEnumerator Ask(List<string> start)
    {
        Finished = Failed = false;
        Said = "";
        Turns = 0;
        yield return Work(start);
        if (!Finished) { messages.Clear(); unsent.Clear(); } // something broke, so start fresh next time
    }

    IEnumerator Work(List<string> start)
    {
        unsent.AddRange(start);
        messages.Add("{\"role\":\"user\",\"content\":[" + string.Join(",", unsent) + "]}");
        unsent.Clear();

        int reminders = 0;
        while (Turns < maxTurns)
        {
            Turns++;
            string reply = null;
            if (Turns > 1 && onThinking != null) onThinking(); // CHANGED: shows people it's deciding, not stuck
            yield return Send(key, front, r => reply = r);
            if (reply == null) { Failed = true; yield break; }

            string content = null, stop = "", words = "";
            var calls = new List<Call>();
            try
            {
                content = Json.Raw(reply, "content");
                var all = (Dictionary<string, object>)Json.Parse(reply);
                stop = Json.Str(all, "stop_reason");
                AddCost(all);
                foreach (object o in Json.Items(all, "content"))
                {
                    var block = (Dictionary<string, object>)o;
                    if (Json.Str(block, "type") == "text") words += Json.Str(block, "text") + " ";
                    if (Json.Str(block, "type") != "tool_use") continue;
                    block.TryGetValue("input", out object input);
                    calls.Add(new Call { id = Json.Str(block, "id"), name = Json.Str(block, "name"),
                                         input = input as Dictionary<string, object> ?? new Dictionary<string, object>() });
                }
            }
            catch (Exception e) { Debug.LogError(name + " sent something we couldn't read: " + e.Message); Failed = true; yield break; }

            if (stop != "tool_use" && stop != "end_turn")
            {
                Debug.LogError(name + " stopped early. Reason: " + stop);
                Failed = true;
                yield break;
            }
            messages.Add("{\"role\":\"assistant\",\"content\":" + content + "}");

            if (calls.Count == 0)
            {
                if (canChat && words.Trim().Length > 0) { Said = words.Trim(); Finished = true; yield break; }
                if (++reminders > 2) { Failed = true; yield break; }
                messages.Add("{\"role\":\"user\",\"content\":[" + Words("Keep going by using a tool. The job isn't finished yet.") + "]}");
                continue;
            }

            // Every action needs an answer, and all the answers go back together.
            var answers = new List<string>();
            bool done = false, trouble = false;
            foreach (Call call in calls)
            {
                var result = new Result();
                Debug.Log(name + " > " + call.name + ": " + Json.Str(call.input, "say"));
                yield return act(call, result);
                var parts = new List<string> { Words(result.text.Length > 0 ? result.text : "Done.") };
                if (result.photo != null) parts.Add(Photo(result.photo));
                answers.Add("{\"type\":\"tool_result\",\"tool_use_id\":" + Json.Quote(call.id)
                          + (result.error ? ",\"is_error\":true" : "") + ",\"content\":[" + string.Join(",", parts) + "]}");
                if (result.finished) done = true;
                if (result.error) trouble = true;
            }
            // CHANGED: when chatting, a problem goes back to Claude first, so it can tell you about it
            if (done && !(canChat && trouble)) { unsent.AddRange(answers); Finished = true; yield break; }
            messages.Add("{\"role\":\"user\",\"content\":[" + string.Join(",", answers) + "]}");
        }
        Debug.LogWarning(name + " used all " + maxTurns + " turns.");
    }

    static string ToJson(Tool t)
    {
        // Every input is required, so list them all.
        var names = new List<string>();
        foreach (string key in ((Dictionary<string, object>)Json.Parse("{" + t.inputs + "}")).Keys) names.Add(Json.Quote(key));
        return "{\"name\":" + Json.Quote(t.name) + ",\"description\":" + Json.Quote(t.description) + ",\"strict\":true"
             + ",\"input_schema\":{\"type\":\"object\",\"additionalProperties\":false,\"properties\":{" + t.inputs + "}"
             + ",\"required\":[" + string.Join(",", names) + "]}}";
    }

    IEnumerator Send(string key, string front, Action<string> done)
    {
        // Joining big pictures into one message is slow, so it runs in the background and the game stays smooth.
        string[] all = messages.ToArray();
        Task<byte[]> work = Task.Run(() => Encoding.UTF8.GetBytes(front + string.Join(",", all) + "]}"));
        while (!work.IsCompleted) yield return null;

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            bool tryAgain;
            using (var web = new UnityWebRequest("https://api.anthropic.com/v1/messages", "POST"))
            {
                web.uploadHandler = new UploadHandlerRaw(work.Result);
                web.downloadHandler = new DownloadHandlerBuffer();
                web.SetRequestHeader("content-type", "application/json");
                web.SetRequestHeader("x-api-key", key);
                web.SetRequestHeader("anthropic-version", "2026-10-21");
                web.timeout = 90;
                yield return web.SendWebRequest();
                if (web.result == UnityWebRequest.Result.Success) { done(web.downloadHandler.text); yield break; }
                tryAgain = attempt < 3 && (web.responseCode == 0 || web.responseCode == 429 || web.responseCode >= 500);
                if (!tryAgain)
                    Debug.LogError(name + ": Claude said no: " + web.responseCode + " " + web.error + "\n" + web.downloadHandler.text);
            }
            if (!tryAgain) break;
            yield return new WaitForSeconds(3f * attempt);
        }
        done(null);
    }

    void AddCost(Dictionary<string, object> reply)
    {
        if (!reply.TryGetValue("usage", out object u) || !(u is Dictionary<string, object> use)) return;
        Dollars += (Json.Num(use, "input_tokens") * 2.0 + Json.Num(use, "cache_creation_input_tokens") * 2.5
                  + Json.Num(use, "cache_read_input_tokens") * 0.1 + Json.Num(use, "output_tokens") * 10.0) / 1000000.0;
    }
}
