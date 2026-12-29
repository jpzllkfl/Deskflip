// Plays a tone through the speakers and records what the PC is playing, both the way DeskFlip does. Needs a sound device.
using System; using System.Collections.Generic; using System.IO; using System.Threading;
namespace DeskFlip { static class SoundTest {
  static short Tone(int i) { return (short)(8000 * Math.Sin(i * 2 * Math.PI * 440 / Sound.Rate)); }
  static bool Try(string name, Action play) {
    List<short> got = new List<short>(); bool go = true; string err = ""; Thread t = new Thread(delegate() { try { Sound.Loopback(delegate(short[] s) { lock (got) got.AddRange(s); }, delegate { return go; }); } catch (Exception e) { err = e.Message; } }); t.Start(); Thread.Sleep(1000);
    play(); Thread.Sleep(500); go = false; t.Join(); if (err != "") { Console.WriteLine(name + ": recording: " + err); return false; }
    int first = -1, last = -1; for (int i = 0; i < got.Count; i += 2) if (Math.Abs((int)got[i]) > 1000) { if (first < 0) first = i; last = i; }
    if (first < 0) { Console.WriteLine(name + ": silence"); return false; }
    // A clean tone never jumps by more than its slope allows, and never rests at zero.
    int jumps = 0, zeros = 0, run = 0, up = 0, lastUp = -1; string where = "", odd = ""; int peak = 0; for (int i = first; i <= last; i += 2) peak = Math.Max(peak, Math.Abs((int)got[i]));
    for (int i = first + 2; i <= last; i += 2) { if (Math.Abs(got[i] - got[i - 2]) > peak * .12) { jumps++; if (jumps <= 12) where += " " + ((i - first) / 2 / 48.0).ToString("0.0"); } if (got[i] == 0) { if (++run == 24) zeros++; } else run = 0; if (got[i - 2] < 0 && got[i] >= 0) { up++; if (lastUp > 0 && Math.Abs((i - lastUp) / 2 - 109) > 2 && odd.Length < 160) odd += " " + ((i - first) / 2 / 48.0).ToString("0.0") + "=" + (i - lastUp) / 2; lastUp = i; } }
    double secs = (last - first) / 2.0 / Sound.Rate, hz = up / secs; Console.WriteLine(name + ": " + secs.ToString("0.00") + " s of tone at " + hz.ToString("0.0") + " Hz, peak " + peak + ", " + jumps + " jumps, " + zeros + " gaps; jumps at ms" + where + "; uneven at ms" + odd);
    return secs > 3 && Math.Abs(hz - 440) < 3 && jumps + zeros < 6; }
  static int Main() {
    bool a = Try("Windows' own player", delegate { MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m); int n = Sound.Rate * 4; w.Write(new char[] { 'R', 'I', 'F', 'F' }); w.Write(36 + n * 4); w.Write(new char[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Sound.Rate); w.Write(Sound.Rate * 4); w.Write((short)4); w.Write((short)16); w.Write(new char[] { 'd', 'a', 't', 'a' }); w.Write(n * 4); for (int i = 0; i < n; i++) { w.Write(Tone(i)); w.Write(Tone(i)); } m.Position = 0; new System.Media.SoundPlayer(m).PlaySync(); });
    Sound.Player p = null;
    bool b = Try("DeskFlip's player", delegate { p = new Sound.Player("test"); int n = 0; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
      while (w.ElapsedMilliseconds < 4000) { while (n * 10 < w.ElapsedMilliseconds) { short[] s = new short[Sound.Step * 2]; for (int i = 0; i < Sound.Step; i++) s[i * 2] = s[i * 2 + 1] = Tone(n * Sound.Step + i); p.Add(s); n++; } Thread.Sleep(3); } });
    Console.WriteLine("blocks played " + p.Played); p.Stop(); Console.WriteLine(a && b ? "Sound works" : "FAIL"); return a && b ? 0 : 1; } } }
