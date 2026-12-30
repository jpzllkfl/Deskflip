// Press Ctrl+Alt+Space and say it: "show work", "both screens", "dim the screens". Windows' own recognizer listens on this PC
// for a few seconds after the key and at no other time. Nothing is recorded or sent anywhere.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace DeskFlip
{
    static class Voice
    {
        static int busy;
        static readonly string[] numbers = { "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };
        public static Dictionary<string, string> Phrases(Engine e)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); List<string> pcs = e.PCs(); foreach (Peer p in e.Far()) pcs.Add(p.Name); int n = e.CurrentLayout.Owners.Length;
            foreach (string pc in pcs) { for (int i = 0; i < n; i++) { string w = n == 2 ? e.Stacked ? i == 0 ? "top" : "bottom" : i == 0 ? "left" : "right" : numbers[Math.Min(8, i)]; d["show " + pc + " on the " + w] = d["put " + pc + " on the " + w] = "show " + pc + " " + (i + 1); } d["lock " + pc] = "lock " + pc; foreach (KeyValuePair<int, string> s in e.SceneList()) if (Layout.Same(s.Value, pc)) d["show " + pc] = "layout " + s.Key; if (!d.ContainsKey("show " + pc)) d["show " + pc] = "show " + pc + " 1"; }
            foreach (string pc in e.Sleepers()) d["wake " + pc] = d["wake up " + pc] = "wake " + pc;
            foreach (KeyValuePair<int, string> s in e.SceneList()) d["layout " + numbers[s.Key - 1]] = "layout " + s.Key;
            d["go home"] = "home"; d["lock everything"] = "lock"; d["good night"] = "sleep"; d["dim the screens"] = "brightness 15"; d["brighten the screens"] = "brightness 80"; d["half brightness"] = "brightness 50"; d["full brightness"] = "brightness 100"; d["desk view"] = "desk"; d["find a file"] = "find"; d["clipboard history"] = "history"; d["take a picture"] = "shot"; return d;
        }
        static Assembly asm; static object New(string t, params object[] a) { return Activator.CreateInstance(asm.GetType("System.Speech.Recognition." + t, true), a); }
        static object Call(object o, string m, params object[] a) { return o.GetType().InvokeMember(m, BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance, null, o, a); }
        // What was said, out of what could be. With pretend, that text is recognized instead of the microphone.
        public static string Hear(ICollection<string> could, int seconds, string pretend)
        {
            asm = Assembly.Load("System.Speech, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35"); string[] l = new string[could.Count]; could.CopyTo(l, 0);
            using (IDisposable r = (IDisposable)New("SpeechRecognitionEngine"))
            {
                object g = New("Grammar", New("GrammarBuilder", New("Choices", new object[] { l }))); Call(r, "LoadGrammar", g); object said; if (pretend != null) said = Call(r, "EmulateRecognize", pretend); else { Call(r, "SetInputToDefaultAudioDevice"); said = Call(r, "Recognize", TimeSpan.FromSeconds(seconds)); }
                if (said == null || pretend == null && (float)said.GetType().GetProperty("Confidence").GetValue(said, null) < .55f) return null; return (string)said.GetType().GetProperty("Text").GetValue(said, null);
            }
        }
        public static void Listen(Engine e)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1) return; e.Hud("Listening", "Try \"show Work on the left\" or \"dim the screens\".", false);
            Thread t = new Thread(delegate()
            {
                try { Dictionary<string, string> d = Phrases(e); string s = Hear(d.Keys, 5, null); if (s == null) e.Hud("I didn't catch that", "Press Ctrl+Alt+Space and try again.", false); else { e.Hud(char.ToUpper(s[0]) + s.Substring(1), "", false); Thread.Sleep(300); string a = e.Run(d[s]); if (!a.StartsWith("ok")) e.Hud(s, a, true); } }
                catch (Exception x) { Exception i = x.InnerException ?? x; Log.Write("Voice: " + i.Message); e.Hud("Can't listen on this PC", "It needs a microphone and a Windows speech language.", true); }
                finally { busy = 0; }
            }); t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }
    }
}
