# AI agents that inspect a scanned room

Two AI agents look through a real 3D-scanned room and mark what's messy. A
talking Advisor walks you through what they found, out loud.
You confirm each find by **nodding yes** or **shaking your head no**.

1. **Scout** takes up to 8 pictures around the room and asks Claude what's out of place.
2. **Plain code** draws a line from each find into the 3D room. No real spot, no marker.
3. **Skeptic** takes new close-ups from other angles and throws out mistakes.
4. **Advisor** flies to each find and asks you about it. Its voice comes from
   where it is. It uses the Mac's free built-in voice, with no AI and no cost.
5. **You** have the final say. Nothing counts until you say yes.

Our favorite catch: the Scout reported a "plastic bag". The Skeptic answered that
it was really the open back of an office chair, distorted by the scan.

## You need first
- A scanned room in Unity: [room-scan](https://github.com/Ayushmaan-Dubey/room-scan)
- AirPods head tracking: [AyushHeadTracker-](https://github.com/Ayushmaan-Dubey/AyushHeadTracker-)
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
   Replace the older `PlayerMove.cs`.
3. In the Mac menu bar: **Tools → Load My Room**, then **Tools → Add Clutter Scout**.
4. Start the AirPods app, then press Play.

## Controls
| Action | Normal | Backup |
|---|---|---|
| Send the agents | X | C |
| Yes, it's clutter | Nod twice | A or Enter |
| No, remove it | Shake your head | B or Backspace |
| Mute the Advisor | | M |
| Test left and right sound | | T |
| Walk | Left stick | WASD |
| Face straight ahead | Y | R |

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

## Use it for something else
For a new challenge, change what the agents look for. In `ClutterScout.cs`:
- `Prompt` tells the Scout what to find.
- `SkepticPrompt` tells the Skeptic what to doubt.

The rest stays the same.

## What we learned
| Problem | Fix |
|---|---|
| Pictures taken from beside a wall showed its back | Skip views where many lines hit the back of a surface. |
| The Scout mistook furniture for clutter | Added the Skeptic, with new angles. |
| An AI that checks a claim tends to agree with it | The Skeptic must describe what it sees before judging. |
| Two items close together became one | Items in the same picture always count as two. |
| The question jumped to another marker mid-nod | Lock the question until the nod or shake is over. |
| One long nod answered twice | Ignore the head for 1.2 seconds after an answer. |

## Check before every demo
- [ ] Press **T**. "Left" comes from the left and "right" from the right. If not,
      turn Apple's Spatial Audio off in Control Center, then check that head
      tracking still works.
- [ ] Replace the robotic Mac voice with a natural one. It's annoying to listen to.
- [ ] Nod and shake work for someone who has never tried it.
- [ ] The key works and the account has credit.

## Test results (Dec 28, one bedroom corner)
| Run | Scout found | Skeptic threw out |
|---|---|---|
| 1 | 12 | 1 |
| 2 | 11 | 2 |
| 3 | 17 | 2 |

Known mistake: it sometimes keeps a "cloth" that is really a torn desk edge.
Answers change a little between runs. We haven't measured accuracy yet.

## Keep it safe
- The key is read from your home folder. Never put it in the project, and never
  share a built app that uses it.
- Pictures of the scanned room are sent to Claude. Hide private things first.
