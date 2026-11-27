// The scripted meeting as Unity data: every colleague line with its speaker, the silence
// before it, an optional pause label, and the generated audio clip.
// Made from Assets/MeetingScript/meeting_script.txt by  VR Meeting > Generate Colleague Lines.
// Do not edit the lines here; edit the text file and generate again.

using System;
using System.Collections.Generic;
using UnityEngine;

public class MeetingScript : ScriptableObject
{
    [Serializable]
    public class Line
    {
        public string speaker;      // "A" or "B"
        public float gapBefore;     // seconds of silence between the previous line and this one
        public string pauseLabel;   // "" for an ordinary gap, else e.g. "open-floor" or "late-start"
        [TextArea(1, 4)] public string text;
        public AudioClip clip;
    }

    public TextAsset source;
    public string nameA = "A";
    public string nameB = "B";
    public List<Line> lines = new List<Line>();

    public string NameOf(string speaker) => speaker == "A" ? nameA : speaker == "B" ? nameB : speaker;
}
