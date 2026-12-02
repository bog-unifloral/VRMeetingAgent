# Kit: a voice-only AI assistant in a VR meeting

Kit is an AI helper that sits on the table in a three-person VR meeting. It has no avatar, only a voice and a small speaker with a light. The project tests one question: when should an AI teammate speak, and when should it stay quiet?

The participant wears a Meta Quest 3 and joins two scripted colleagues, Jordan and Maya, for a sprint-planning meeting about an EHR patient portal. Kit listens. When the room goes silent at a point where the team misses something, Kit plays a short chime to ask for the floor. It speaks only after someone gives it the go-ahead, and it stops at once when a person talks over it.

[![Kit demo](docs/media/kit_demo_preview.gif)](docs/media/kit_demo.mp4)

**[Watch the full demo (3:33)](docs/media/kit_demo.mp4)**. The session uses the Auto condition.

## What it does

- **Turn-taking for an AI agent.** Kit does not interrupt. In Auto mode, it bids for the floor after 3 seconds of silence at a scripted "blind spot" or "stall" moment. The bid is a chime, not speech.
- **Go-ahead rules.** The participant accepts the bid (X on the left controller) or waives it (Y). If the participant does not answer within 1.2 seconds, a colleague says "Go ahead, Kit." A second rule lets Kit speak only after the participant accepts.
- **Barge-in.** Kit yields when a person talks over it, with a fade-out of less than 250 ms. In the demo, Jordan cuts Kit off on purpose to test this.
- **Direct questions.** Colleagues can ask Kit a question by name. The participant can also hold the left trigger and talk to Kit (push-to-talk).
- **Three conditions** for comparison: Auto, Wizard of Oz (an operator triggers the bids from a panel), and Off (no Kit).
- **Living room.** Colleagues turn their heads to the speaker, move their jaws with their voices, nod, and switch to talking animations. A Kanban board on the wall screen updates as the team makes decisions, and it shows different outcomes with and without Kit.
- **Session logs.** Each run writes a CSV of timed events (lines, pauses, bids, go-aheads, barge-ins) to `SessionLogs/`. That folder is not in git because it holds participant data.

## How it works

Everything runs locally on one Windows laptop. No cloud APIs.

| Part | Tool |
| --- | --- |
| Engine and VR | Unity 6 (6000.6), URP, OpenXR, XR Interaction Toolkit, Meta Quest 3 over Link |
| Speech to text | [Speaches](https://github.com/speaches-ai/speaches) with faster-distil-whisper-small.en |
| Live replies (push-to-talk) | [Ollama](https://ollama.com) with Gemma (`gemma4:e2b`) |
| Voices | Kokoro-82M through Speaches (Kit, Jordan, Maya) |

The meeting is a plain text file, [`Assets/MeetingScript/meeting_script.txt`](Assets/MeetingScript/meeting_script.txt). It holds the colleagues' lines, the pauses where Kit can bid, Kit's prepared lines, and the board changes. When you save it, the editor generates the voice clips again.

The scene is generated, so do not edit it by hand. `OfficeRoomBuilder` builds `Assets/Scenes/OfficeMeeting.unity` from the models and from `Assets/MeetingRoom/MeetingConfig.asset`, where all tuning values live.

### Main scripts

| Script | Job |
| --- | --- |
| `ColleaguePlayer` | Plays the meeting script and runs Kit's turn-taking (bids, go-aheads, barge-in) |
| `AgentVoice` | Kit's voice: chime, speech, and fast fade-out when someone barges in |
| `KitOrb` | Kit's light: idle glow, pulse on the chime, brighter while speaking |
| `MicMonitor` | Detects when the participant is speaking |
| `PushToTalk`, `OpenAIClient` | Push-to-talk pipeline: Speaches, then Ollama, then Kokoro. `OpenAIClient` uses the OpenAI API format that Speaches supports. It does not connect to OpenAI. |
| `OperatorPanel` | The operator's controls on the laptop screen: mode, go-ahead rule, start, Wizard of Oz bids |
| `ColleagueAvatar`, `SelfAvatar` | Colleague animation, gaze and jaw; the participant's seated body (optional, off by default) |
| `KanbanBoard` | The board on the wall screen |
| `SessionLog` | The CSV event log |

Editor tools are in `Assets/Editor`. `MeetingAutoSync` keeps materials, voices and the scene up to date without menu clicks. `GitSync` adds **VR Meeting > Save to GitHub** (Ctrl+Alt+S).

## Run it

1. Install Unity 6000.6.9f1 with Windows build support, then open the project.
2. Install [Ollama](https://ollama.com) and pull the model: `ollama pull gemma4:e2b`.
3. Install [Speaches](https://github.com/speaches-ai/speaches) and the Kokoro and faster-whisper models. Unity tries to start Speaches when the project opens.
4. Connect a Quest 3 with Quest Link, then press Play. The `OfficeMeeting` scene opens by itself.
5. In the operator panel on the laptop screen, enter the participant's name, choose the mode and go-ahead rule, and start the meeting (Enter).

Controls: the left controller is Kit's. X accepts a bid, Y waives it, and the trigger is push-to-talk (Space on the keyboard). O hides the operator panel. C lines up your view with your avatar again.

## Status

This is a small prototype that shows the technical pieces working together. It is not a finished study tool. The meeting is scripted, and speech detection uses a simple loudness gate.

## Third-party assets

See [CREDITS.md](CREDITS.md). Some character models and animations in this repository come from Renderpeople and Adobe Mixamo. Their licenses may not allow you to redistribute the raw files. They are here only so the prototype runs as-is. If you reuse this project, download those assets from their original sources under your own account.
