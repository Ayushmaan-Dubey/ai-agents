# AI agents that inspect a scanned room

Two AI agents look through a real 3D-scanned room and mark what's messy. A
talking Advisor walks you through what they found, out loud.
You confirm each find by **nodding yes** or **shaking your head no**.

1. **Scout** (yellow vest) walks around, takes up to 10 pictures with a phone, and asks
   Claude what's out of place. Yellow lines show what each picture covers.
2. **Plain code** draws a line from each find into the 3D room. No real spot, no marker.
3. **Skeptic** (white coat) checks new close-ups from other angles and throws out
   mistakes. She walks over, points at each one and shakes her head before it disappears.
4. **Advisor** is a life-size person who walks around the furniture, stands by each
   find, points at it and asks you about it. Her lips match her words, and her voice
   comes from her mouth. She has a natural voice that runs on the Mac, so it's free and works without internet.
5. **You** have the final say. Nothing counts until you say yes.

Our favorite catch: the Scout reported a "plastic bag". The Skeptic answered that
it was really the open back of an office chair, distorted by the scan.

## You need first
- A scanned room in Unity: [room-scan](https://github.com/Ayushmaan-Dubey/room-scan)
- AirPods head tracking: [head-tracking-with-airpods](https://github.com/Ayushmaan-Dubey/head-tracking-with-airpods)
- An Xbox controller (or use the keyboard)
- A Claude API key with a little credit, from platform.claude.com

## Setup
1. Save your key. Paste this in Terminal, press Enter, paste the key, press Enter.
   Nothing shows while you paste.
   ```
   read -s "K?Paste your key, then press Enter: " && mkdir -p ~/.config/clutter-scout && printf '%s' "$K" > ~/.config/clutter-scout/claude_key && chmod 600 ~/.config/clutter-scout/claude_key && unset K && echo " Saved"
   ```
   One key works for every agent.
2. Copy `Unity/Scripts/*` to `Assets/Scripts/` and `Unity/Editor/*` to `Assets/Editor/`.
   Replace the older `PlayerMove.cs`. Copy the `Unity/Resources` folder into `Assets/`.
   Unity sets up the character by itself. She may be solid blue-green for about
   10 seconds the first time.
3. In the Mac menu bar: **Tools → Load My Room**, then **Tools → Add Clutter Scout**.
4. Give her the natural voice: `bash voice/setup.sh`. It downloads about 500 MB once, then says a line so you can hear it.
5. Start the AirPods app, then press Play.

## Controls
| Action | Normal | Backup |
|---|---|---|
| Send the agents | X | C |
| Yes, it's clutter | Nod twice | A or Enter |
| No, remove it | Shake your head | B or Backspace |
| Mute the Advisor | | M |
| Test left and right sound | | T |
| Test the lips ("Bob. Pop.") | | L |
| Lips earlier or later | | [ or ] |
| Talk to the Advisor | Hold RB | Hold V |
| Walk | Left stick | WASD |
| Smooth head on or off | | P |
| Face straight ahead | Y | R |

## See it on a phone headset
[headset-without-airpods](https://github.com/Ayushmaan-Dubey/headset-without-airpods) puts you in the
room with the agents. The Mac still runs everything in this project. `PhoneBridge.cs` tells the phone
how each agent is standing about 30 times a second, and the phone tells the Mac where your head is and
which buttons you press. `RoomWire.cs` is how they talk, and must be the same in both projects.
It turns on by itself once the phone app has been built. The Claude key never leaves the Mac.

## Marker colors
| Color | Meaning |
|---|---|
| Yellow | Waiting for the Skeptic |
| Blue | The Skeptic agrees |
| Red | Thrown out |
| Green | You said yes |

## How nodding works
Looking around is one smooth move. A nod or shake quickly goes back and forth, so
the code counts swings: down-up-down is 3. It needs 3 swings within 1.6 seconds,
mostly in one direction, and it only listens while a question is on screen.

If it misses you, select **Clutter Scout** and lower **Nod Degrees** or
**Shake Degrees**. If it answers by accident, raise them.

## How the agents make their own choices (tool calling)
The Scout and the Skeptic aren't just prompts. Each one gets a job and a list of actions.
Claude picks an action, our code does it in the 3D room, Claude sees the result, and it
picks the next one. This repeats until the job is done. Their bodies walk where the AI chose.

| Agent | Actions it can choose |
|---|---|
| Scout | `look_around` (walk and take a picture), `mark_items`, `finish` |
| Skeptic | `look_at` (see an item from any side, standing or crouching), `measure` (real size in cm), `decide` |
| Advisor | `answer_items`, `put_back` (undo), `show_item`, `send_scout`, `send_skeptic`, `start_search` |

Plain code keeps them honest:
- The Scout can't finish until it has seen most of the room. If it tries, it's told what it missed.
- The Skeptic can't judge an item it hasn't looked at.
- Both have a limit on pictures and turns, so they can't run forever.

Files: `AgentBrain.cs` (the loop, works for any agent), `ClutterScoutAgents.cs` (jobs and
actions), `Json.cs` (reads replies). To add an agent, give `AgentBrain` a job, a list of
tools, and a function that does each action.

It's slower than the older way, where our code picked the pictures. For a quick run,
select **Clutter Scout** and turn off **Use Tools**. The older way is also the backup if
an agent fails.

## Talking to the Advisor
Hold **RB** on the controller (or **V**), talk, and let go. Try "What's the worst mess?",
"Skip the cables", "Put that one back" or "Check behind the chair again".

1. `Listener.cs` records from the Mac's own mic. The AirPods mic would make AirPods sound worse.
2. [yap](https://github.com/finnvoor/yap) turns it into text on the Mac, for free. Set up once: `brew install yap`
   - **"I only heard silence"?** On macOS, Unity may never ask for the microphone, so it isn't in System Settings > Privacy & Security > Microphone. Fix: quit Unity and start it from Terminal, which already has microphone access (keep that window open):
     `/Applications/Unity/Hub/Editor/6000.0.85f2/Unity.app/Contents/MacOS/Unity -projectPath ~/code/ControllerTest`
3. `AdvisorAgent.cs` gives Claude your words, the item list and a picture of what you see.
4. She does it with a tool, or just answers. She remembers the conversation.

No LiveKit needed, because it all runs on one Mac. It would help if people on different
computers had to talk to each other.

The recording stays on the Mac and is deleted. Your words and the picture go to Claude.

## Her voice
`voice/speak.py` runs [Kokoro](https://github.com/thewh1teagle/kokoro-onnx), a small voice AI, on the Mac. Unity starts it by itself
(`NaturalVoice.cs`) and she says each line sentence by sentence, so she can start talking before the rest is made.
If it isn't set up or breaks, she uses the Mac's built-in voice.

- **Other voices:** change **Natural Voice** in `Advisor.cs`. Good ones: `af_heart`, `af_bella`, `af_nicole`, `bf_emma` (British).
- **What she says:** the Skeptic writes the question for each item, because it saw the item. Her other lines are in `Advisor.cs`.

## How the bodies work
`AdvisorBody.cs` is one body script for all three people. `Advisor.cs` runs the Advisor.
`Crew.cs` runs the Scout and the Skeptic. The Scout's pictures are real: each one is
taken when he gets to its spot. With tool calling on, the Skeptic
also walks to each spot she chose to look from.

- **Characters:** Microsoft Rocketbox avatars with real recorded moves (stand,
  talk, nod, shake, walk). Blender joined each one into one file, like `Advisor.fbx`.
- **Walking:** at the start, the code checks the floor in 15 cm squares and marks
  where a person fits. She takes the shortest free path, around you and the furniture.
- **Where she stands:** near the find, not in front of it, and not too close to you.
- **Pointing and looking:** added on top of the recorded moves. She uses the closer arm.
- **Lips:** the voice knows which sound it makes and when, so `voice/lips.py` turns that into
  exact lip shapes: "b" shuts her lips, "ah" opens them, "oo" makes them round. Only the backup
  voice needs guessing from the sound (`MouthTrack.cs`).
- **AirPods delay:** AirPods play sound a little late, so her lips wait 0.2 seconds. On the Mac's own speakers they
  barely wait. She notices which one you're using within about 15 seconds.
  Press **L** to check, then **[** or **]** to adjust. It remembers your setting.
- **Sharing the floor:** they keep about 70 cm apart, and step aside when they block
  something you're deciding on.
- If the Advisor's character is missing, a floating purple ball talks instead.

## Use it for something else
For a new challenge, change what the agents look for. In `ClutterScoutAgents.cs`:
- `ScoutJob` tells the Scout what to find.
- `SkepticJob` tells the Skeptic what to doubt.

The older way uses `Prompt` and `SkepticPrompt` in `ClutterScout.cs`.

The rest stays the same.

## What we learned
| Problem | Fix |
|---|---|
| Pictures taken from beside a wall showed its back | Skip views where many lines hit the back of a surface. |
| The Scout mistook furniture for clutter | Added the Skeptic, with new angles. |
| An AI that checks a claim tends to agree with it | The Skeptic must describe what it sees before judging. |
| Two items close together became one | Items in the same picture always count as two. |
| The question jumped to another marker mid-nod | Lock the question until the nod or shake is over. |
| Her mouth only followed loudness, so it looked fake | Get the exact sounds and their timing from the voice, and wait for the AirPods delay. |
| Guessing lip shapes from the sound missed 1 in 3 of "p", "b" and "m" | The voice model works out how long each sound lasts but doesn't share it. `lips.py` adds that as an output. Its times run 50 ms late, so we shift them. |
| She talked about one thing while the screen asked about another | The screen only asks about what she's saying. |
| A head shake for one question counted for the next one | A new question ignores your head for 1 second, and close markers can't steal it. |
| One long nod answered twice | Ignore the head for 1.2 seconds after an answer. |

## Check before every demo
- [ ] Press **T**. "Left" comes from the left and "right" from the right. If not,
      turn Apple's Spatial Audio off in Control Center, then check that head
      tracking still works.
- [ ] Press **L**. Her lips match the sound on the headphones you'll use that day.
- [ ] The natural voice is set up on the demo Mac. Do it before the event, because hackathon Wi-Fi is slow.
- [ ] Nod and shake work for someone who has never tried it.
- [ ] The key works and the account has credit.

## Test results (Dec 28, one bedroom corner)
| Run | Scout found | Skeptic threw out |
|---|---|---|
| 1 | 12 | 1 |
| 2 | 11 | 2 |
| 3 | 17 | 2 |

**With tool calling (Dec 29):** the Scout marked 9 things and the Skeptic threw out 1. The
one it threw out was the fake "dark cloth", which the older way kept getting wrong. It took
about 80 seconds instead of about 30, and cost about $0.15. That's one run, so it needs more.

Known mistake of the older way: it sometimes keeps a "cloth" that is really a torn desk edge.
Answers change a little between runs. We haven't measured accuracy yet.

## Keep it safe
- The key is read from your home folder. Never put it in the project, and never
  share a built app that uses it.
- Pictures of the scanned room are sent to Claude. Hide private things first.

## Credits
The bodies and moves are from
[Microsoft Rocketbox](https://github.com/microsoft/Microsoft-Rocketbox), MIT license.
The license is in `Unity/Resources/LICENSE.md`.
