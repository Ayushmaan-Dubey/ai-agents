using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Runs the Scout's and the Skeptic's bodies, so you can see the team working.
// The Scout walks to each spot and takes the pictures the AI really gets.
// The Skeptic walks to the finds, and points at the mistakes before they disappear.
// The Clutter Scout adds this for you. You don't need to put it in the scene.
[DefaultExecutionOrder(100)] // runs after the bodies have moved
public class Crew : MonoBehaviour
{
    [HideInInspector] public ClutterScout scout;

    AdvisorBody finder, checker;
    Transform phone;
    LineRenderer view;           // shows what the picture covers
    float viewUntil;
    bool scoutBusy, checkerBusy;
    float nextLook;
    readonly Queue<ClutterScout.Finding> mistakes = new Queue<ClutterScout.Finding>();
    readonly HashSet<ClutterScout.Finding> pointedAt = new HashSet<ClutterScout.Finding>();
    readonly HashSet<ClutterScout.Finding> visited = new HashSet<ClutterScout.Finding>();

    IEnumerator Start()
    {
        yield return null; yield return null; // the Advisor gets the first place to stand
        finder = Make("Scout", new Color(1f, 0.85f, 0.2f), 1.35f, 1.0f, "body", "head", "helmet");
        checker = Make("Skeptic", new Color(0.4f, 0.8f, 1f), 1.2f, 1.22f, "head", "hair", "body", "stetoskop");
        finder.rightHandOnly = true;

        var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "Scout phone";
        Destroy(box.GetComponent<Collider>());
        phone = box.transform;
        phone.localScale = new Vector3(0.15f, 0.075f, 0.01f);
        var black = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        black.SetColor("_BaseColor", new Color(0.03f, 0.03f, 0.04f));
        var boxLook = box.GetComponent<Renderer>();
        boxLook.material = black;
        scout.HideInPictures(boxLook);
        box.SetActive(false);

        view = new GameObject("Scout view").AddComponent<LineRenderer>();
        view.material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        view.material.SetColor("_BaseColor", new Color(1f, 0.85f, 0.2f));
        view.startWidth = view.endWidth = 0.012f;
        view.enabled = false;
        scout.HideInPictures(view);

        StartCoroutine(SkepticAtWork());
    }

    AdvisorBody Make(string name, Color color, float speed, float clipSpeed, params string[] parts)
    {
        var body = new GameObject(name + " human").AddComponent<AdvisorBody>();
        body.walkSpeed = speed;
        body.clipSpeed = clipSpeed;
        if (body.Build(scout, name, color, parts)) body.Teleport(body.QuietPlace(You, Things()));
        return body;
    }

    // CHANGED: new. Tells the phone about the Scout's phone and the lines that show what a picture covers.
    public void Fill(RoomFrame f)
    {
        f.hasPhone = phone != null && phone.gameObject.activeSelf;
        if (f.hasPhone) PhoneBridge.Put(f.phone, 0, phone.position, phone.rotation);
        if (view == null || !view.enabled) return;
        f.line = new float[view.positionCount * 3];
        for (int i = 0; i < view.positionCount; i++)
        {
            Vector3 p = view.GetPosition(i);
            f.line[i * 3] = p.x; f.line[i * 3 + 1] = p.y; f.line[i * 3 + 2] = p.z;
        }
        f.lineColor = PhoneBridge.Bytes(view.material.GetColor("_BaseColor"));
    }

    static Vector3 You { get { return Camera.main.transform.position; } }

    // The things you may want to look at.
    List<Vector3> Things()
    {
        var list = new List<Vector3>();
        if (scout.Asked != null) list.Add(scout.Asked.spot);
        else foreach (var f in scout.Unanswered()) list.Add(f.spot);
        if (list.Count == 0) list.Add(You + Camera.main.transform.forward * 3f);
        return list;
    }

    // ---------------- the Scout ----------------

    public IEnumerator GoTakePicture(ClutterScout.Shot shot)
    {
        if (finder == null || !finder.Ready) yield break;
        scoutBusy = true;
        Vector3 place = finder.FreeNear(shot.pos, You);
        if (Vector3.Distance(place, finder.Goal) > 0.2f)
        {
            finder.pointAt = finder.lookAt = null;
            finder.WalkTo(place);
            float giveUp = Time.time + 5f;
            while (finder.Walking && Time.time < giveUp) yield return null;
        }
        Vector3 middle = ClutterScout.EdgeOf(shot, 0.5f, 0.5f);
        finder.lookAt = finder.pointAt = middle;
        yield return new WaitForSeconds(0.55f); // turns and holds up the phone
    }

    // Draws the edges of the picture for a moment, like a camera frame.
    public void Flash(ClutterScout.Shot shot)
    {
        if (view == null || !finder.Ready) return;
        view.material.SetColor("_BaseColor", new Color(1f, 0.85f, 0.2f));
        Vector3 hand = finder.RightHand.position;
        Vector3 a = ClutterScout.EdgeOf(shot, 0.02f, 0.02f), b = ClutterScout.EdgeOf(shot, 0.98f, 0.02f);
        Vector3 c = ClutterScout.EdgeOf(shot, 0.98f, 0.98f), d = ClutterScout.EdgeOf(shot, 0.02f, 0.98f);
        var line = new[] { hand, a, b, hand, c, b, c, d, hand, d, a };
        view.positionCount = line.Length;
        view.SetPositions(line);
        view.enabled = true;
        viewUntil = Time.time + 0.45f;
    }

    public void ScoutDone()
    {
        scoutBusy = false;
        Think(true, "");
        nextLook = 0f;
        if (finder != null) finder.pointAt = finder.lookAt = null;
    }

    // ---------------- the Skeptic ----------------

    // Waits until the Skeptic has pointed at the mistake. Never waits too long.
    public IEnumerator SkepticRejects(ClutterScout.Finding f)
    {
        if (checker == null || !checker.Ready) { yield return new WaitForSeconds(1.5f); yield break; }
        mistakes.Enqueue(f);
        float giveUp = Time.time + 14f;
        while (!pointedAt.Contains(f) && Time.time < giveUp) yield return null;
        pointedAt.Add(f); // too late to point at it now
    }

    // ---------------- actions the AI asks for ----------------

    // CHANGED: new. Shows what an agent is thinking above its head.
    public void Think(bool isScout, string words, float seconds = 7f)
    {
        AdvisorBody body = isScout ? finder : checker;
        if (body != null && body.Ready) body.Think(words, seconds);
    }

    public IEnumerator SkepticLooks(Vector3 eye, Vector3 target)
    {
        if (checker == null || !checker.Ready) yield break;
        checkerBusy = true;
        checker.pointAt = null;
        Vector3 place = checker.FreeNear(eye, You);
        if (Vector3.Distance(place, checker.Goal) > 0.2f)
        {
            checker.lookAt = null;
            checker.WalkTo(place);
            float giveUp = Time.time + 5f;
            while (checker.Walking && Time.time < giveUp) yield return null;
        }
        checker.lookAt = target;
        yield return new WaitForSeconds(0.45f);
    }

    public void SkepticFlash(Vector3 pos, Quaternion rot, float fov)
    {
        if (view == null || checker == null || !checker.Ready) return;
        view.material.SetColor("_BaseColor", new Color(0.4f, 0.8f, 1f));
        Vector3 eyes = checker.Mouth + Vector3.up * 0.08f;
        Vector3 a = ClutterScout.EdgeOf(pos, rot, fov, 0.02f, 0.02f), b = ClutterScout.EdgeOf(pos, rot, fov, 0.98f, 0.02f);
        Vector3 c = ClutterScout.EdgeOf(pos, rot, fov, 0.98f, 0.98f), d = ClutterScout.EdgeOf(pos, rot, fov, 0.02f, 0.98f);
        var line = new[] { eyes, a, b, eyes, c, b, c, d, eyes, d, a };
        view.positionCount = line.Length;
        view.SetPositions(line);
        view.enabled = true;
        viewUntil = Time.time + 0.45f;
    }

    public IEnumerator SkepticPoints(ClutterScout.Finding f)
    {
        if (checker == null || !checker.Ready) yield break;
        checkerBusy = true;
        if (Vector3.Distance(checker.transform.position, f.spot) > 2f) yield return VisitFind(f, 4f);
        checker.lookAt = checker.pointAt = f.spot;
        yield return new WaitForSeconds(0.5f);
        checker.Gesture("No");
        yield return new WaitForSeconds(0.9f);
        checker.pointAt = null;
    }

    public void SkepticNods() { if (checker != null && checker.Ready) checker.Gesture("Yes"); }

    public void SkepticDone()
    {
        Think(false, "");
        checkerBusy = false;
        nextLook = 0f;
        if (checker != null) checker.pointAt = checker.lookAt = null;
    }

    IEnumerator SkepticAtWork()
    {
        while (true)
        {
            yield return null;
            if (checker == null || !checker.Ready) yield break;
            if (scout.ToolsRunning) continue; // CHANGED: the AI is steering her itself
            if (scout.CurrentPhase == ClutterScout.Phase.Scouting) { visited.Clear(); pointedAt.Clear(); mistakes.Clear(); }

            if (mistakes.Count > 0)
            {
                var f = mistakes.Dequeue();
                if (f.marker == null || pointedAt.Contains(f)) continue;
                checkerBusy = true;
                yield return VisitFind(f, 4f);
                if (f.marker != null)
                {
                    checker.pointAt = f.spot;
                    yield return new WaitForSeconds(0.5f);
                    checker.Gesture("No");
                    yield return new WaitForSeconds(0.7f);
                    pointedAt.Add(f); // now it disappears
                    yield return new WaitForSeconds(0.6f);
                }
                checker.pointAt = checker.lookAt = null;
                checkerBusy = false;
                nextLook = 0f;
            }
            else if (scout.CurrentPhase == ClutterScout.Phase.Checking)
            {
                // Looks closely at the next find while the AI checks it.
                ClutterScout.Finding next = null;
                float closest = float.PositiveInfinity;
                foreach (var f in scout.Unanswered())
                {
                    float far = Vector3.Distance(f.spot, checker.transform.position);
                    if (!visited.Contains(f) && far < closest) { closest = far; next = f; }
                }
                if (next == null) continue;
                visited.Add(next);
                checkerBusy = true;
                yield return VisitFind(next, 3f);
                float until = Time.time + 1f;
                while (Time.time < until && mistakes.Count == 0) yield return null;
                if (next.skepticNote.StartsWith("Skeptic agrees")) checker.Gesture("Yes");
                checkerBusy = false;
            }
        }
    }

    IEnumerator VisitFind(ClutterScout.Finding f, float longest)
    {
        checker.lookAt = f.spot;
        if (checker.FindPlace(You, Camera.main.transform.forward, f.spot, out Vector3 place)
            && Vector3.Distance(place, checker.Goal) > 0.4f)
            checker.WalkTo(place);
        float giveUp = Time.time + longest;
        while (checker.Walking && Time.time < giveUp) yield return null;
    }

    // ---------------- waiting ----------------

    void LateUpdate()
    {
        if (view != null && view.enabled && Time.time > viewUntil) view.enabled = false;

        if (phone != null && finder != null && finder.Ready)
        {
            bool holding = scoutBusy && finder.pointAt.HasValue;
            if (phone.gameObject.activeSelf != holding) phone.gameObject.SetActive(holding);
            if (holding)
            {
                Vector3 to = (finder.pointAt.Value - finder.RightHand.position).normalized;
                phone.position = finder.RightHand.position + to * 0.12f;
                phone.rotation = Quaternion.LookRotation(to);
            }
        }

        if (Time.time < nextLook) return;
        nextLook = Time.time + 1.5f;
        bool working = scout.CurrentPhase == ClutterScout.Phase.Checking;
        if (!scoutBusy) StepAside(finder);
        if (!checkerBusy && !working) StepAside(checker);
    }

    // Only moves when standing in the way, so they don't wander around.
    void StepAside(AdvisorBody body)
    {
        if (body == null || !body.Ready || body.Walking) return;
        List<Vector3> things = Things();
        // Watches the thing you're deciding on, or you if there's nothing yet.
        body.lookAt = scout.Asked != null ? scout.Asked.spot : (Vector3?)null;
        Vector3 here = body.transform.position, you = You;
        here.y = you.y = 0f;
        if (AdvisorBody.InTheWay(here, you, things) < 0.3f && Vector3.Distance(here, you) > 0.8f) return;
        Vector3 place = body.QuietPlace(you, things);
        if (Vector3.Distance(place, here) > 0.4f) body.WalkTo(place);
    }
}
