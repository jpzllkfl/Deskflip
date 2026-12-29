// Plays a tone through the speakers and records what the PC is playing, both the way DeskFlip does. Needs a sound device.
using System; using System.Collections.Generic; using System.Threading;
namespace DeskFlip { static class SoundTest { static int Main() {
  List<short> got = new List<short>(); DateTime end = DateTime.UtcNow.AddSeconds(6); string err = "";
  Thread t = new Thread(delegate() { try { Sound.Loopback(delegate(short[] s) { lock (got) got.AddRange(s); }, delegate { return DateTime.UtcNow < end; }); } catch (Exception e) { err = e.Message; } }); t.Start(); Thread.Sleep(1000);
  Sound.Player p = new Sound.Player("test"); int n = 0; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew();
  while (w.ElapsedMilliseconds < 4000) { while (n * 10 < w.ElapsedMilliseconds + 60) { short[] s = new short[Sound.Step * 2]; for (int i = 0; i < Sound.Step; i++) s[i * 2] = s[i * 2 + 1] = (short)(8000 * Math.Sin((n * Sound.Step + i) * 2 * Math.PI * 440 / Sound.Rate)); p.Add(s); n++; } Thread.Sleep(5); }
  t.Join(); p.Stop(); if (err != "") { Console.WriteLine("FAIL recording: " + err); return 1; }
  // Count upward crossings over the loud part.
  int first = -1, last = -1, up = 0; for (int i = 2; i < got.Count; i += 2) { if (Math.Abs((int)got[i]) > 1000) { if (first < 0) first = i; last = i; } if (first >= 0 && got[i - 2] < 0 && got[i] >= 0) up++; }
  double secs = first < 0 ? 0 : (last - first) / 2.0 / Sound.Rate, hz = secs > 0 ? up / secs : 0; Console.WriteLine("recorded " + got.Count / 2 / (double)Sound.Rate + " s, heard " + secs.ToString("0.0") + " s of tone at " + hz.ToString("0") + " Hz, blocks played " + p.Played);
  bool ok = secs > 3 && Math.Abs(hz - 440) < 12; Console.WriteLine(ok ? "Sound works" : "FAIL"); return ok ? 0 : 1; } } }
