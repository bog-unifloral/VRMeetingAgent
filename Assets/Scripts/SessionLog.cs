// One CSV file per meeting run, in <project>/SessionLogs (kept out of git: it holds participant data).
// File name: date_time_participant_mode_goahead.csv
// Columns: time_s (from the meeting start), event, actor, detail, scene, label
//
// Events:
//   meeting_start, meeting_end, meeting_stopped
//   line_start, line_end                 a colleague line (detail: the text; note in label)
//   participant_start, participant_end   the participant speaking (detail: slot, pause or kit)
//   pause_start                          a scripted pause (label: blindspot, stall, ...)
//   kit_bid                              Kit chimes (detail: auto or operator)
//   kit_accept, kit_waive                the participant's answer (detail: controller or panel)
//   kit_goahead_colleague                a colleague gave the go-ahead
//   kit_no_answer                        no answer in time (ParticipantOnly), Kit yields
//   kit_speech_start, kit_speech_end
//   kit_yield                            Kit stops talking (detail: the reason)

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public class SessionLog
{
    public string FilePath { get; private set; }
    StreamWriter writer;
    readonly Func<float> clock;
    readonly Func<string> scene;

    public SessionLog(Func<float> clock, Func<string> scene)
    {
        this.clock = clock;
        this.scene = scene;
    }

    public void Open(string participant, KitMode mode, GoAheadPolicy policy)
    {
        Close();
        try
        {
            string folder = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SessionLogs");
            Directory.CreateDirectory(folder);
            string name = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + Safe(participant) + "_" + mode + "_" + policy + ".csv";
            FilePath = Path.Combine(folder, name);
            writer = new StreamWriter(FilePath, false, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine("time_s,event,actor,detail,scene,label");
        }
        catch (Exception e)
        {
            writer = null;
            Debug.LogWarning("[Log] Could not open the session log: " + e.Message);
        }
    }

    public void Write(string evt, string actor = "", string detail = "", string label = "")
    {
        if (writer == null) return;
        writer.WriteLine(string.Join(",",
            clock().ToString("0.000", CultureInfo.InvariantCulture), evt, Csv(actor), Csv(detail), Csv(scene()), Csv(label)));
    }

    public void Close()
    {
        writer?.Dispose();
        writer = null;
    }

    static string Csv(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    static string Safe(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in string.IsNullOrEmpty(s) ? "participant" : s)
            sb.Append(char.IsLetterOrDigit(c) ? c : '-');
        return sb.ToString();
    }
}
