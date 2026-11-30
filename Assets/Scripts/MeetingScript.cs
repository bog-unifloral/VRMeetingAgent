// The scripted meeting as Unity data. Made from Assets/MeetingScript/meeting_script.txt by the
// auto-sync (MeetingScriptTools.Generate). Do not edit here; edit the text file.
// Text may hold {NAME}: the clips say "Alex" there, and ParticipantName re-voices them in Play.

using System;
using System.Collections.Generic;
using UnityEngine;

public class MeetingScript : ScriptableObject
{
    [Serializable]
    public class Line
    {
        [Tooltip("line, alex, alex? (optional Alex slot), kit (Kit speaks now) or board (a Kanban change)")]
        public string kind = "line";
        public string speaker;        // "A" or "B" for colleague lines
        public float gapBefore;       // seconds of silence before this line
        public string pauseLabel;     // "" for an ordinary gap, else e.g. "blindspot", "stall"
        [TextArea(1, 4)] public string text;
        public AudioClip clip;

        public string scene;          // scene title that starts at this line, or ""
        public string condition;      // "", "kit" (only if Kit just spoke), "nokit" (only if it did not)
        public string kitMode;        // "", "on" (WITH-KIT: only in runs with Kit), "off" (NO-KIT: only in runs without Kit)
        public bool bridge;           // say a short acknowledgment first if Alex just spoke
        public float bargeAfter = -1; // >= 0: start this many seconds after Kit starts speaking, cutting Kit off

        // Alex slots
        public float wait;            // seconds of silence before prompting Alex or moving on
        public string promptSpeaker;  // who asks Alex if he stays silent
        [TextArea(1, 2)] public string promptText;
        public AudioClip promptClip;

        public string label;          // for Kit lines: blindspot, stall, invoked
        public string column;         // board rows and cards: the column
        public string note;           // board rows and cards: the card's note (null: keep the note)
        public bool longTurn;         // for acknowledgments: used after a long Alex turn ("Let's park that.")
    }

    public TextAsset source;
    [Tooltip("Hash of meeting_script.txt when the voices were generated; used to spot changes.")]
    public string sourceHash;
    public string nameA = "A";
    public string nameB = "B";
    public string voiceA = "am_michael";
    public string voiceB = "bf_emma";
    public string voiceKit = "af_heart";
    public List<Line> lines = new List<Line>();
    public List<Line> acks = new List<Line>();       // short acknowledgments per speaker, for bridges
    public List<Line> goAheads = new List<Line>();   // "Go ahead, Kit." per speaker
    public List<Line> kitLines = new List<Line>();   // Kit's prepared lines by label
    public List<string> boardColumns = new List<string>();   // Kanban columns, left to right
    public List<Line> boardCards = new List<Line>();         // cards on the board at the start

    public string NameOf(string speaker) => speaker == "A" ? nameA : speaker == "B" ? nameB : speaker;

    public string VoiceOf(string speaker) => speaker == "A" ? voiceA : speaker == "B" ? voiceB : voiceKit;

    public Line KitLine(string label) => kitLines.Find(k => k.label == label);
}
