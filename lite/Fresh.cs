// New versions on Linux and the Mac: fetched from this project's releases, checked against the SHA-256 GitHub lists, then swapped in.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace DeskFlip
{
    static class Fresh
    {
        const string Api = "https://api.github.com/repos/jpzllkfl/Deskflip/releases?per_page=20";
        public class Found { public Version V; public string Url = "", Digest = ""; }
        static Version Number(string t) { Version v; return Version.TryParse((t ?? "").Trim().TrimStart('v'), out v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null; }
        // The highest version that has a download for this system.
        public static Found Newest(string json, string asset, bool test = false)
        {
            Found best = null; List<object> all = Json.Parse(json) as List<object>; if (all == null) return null;
            foreach (object x in all)
            {
                Version v = Number(Json.Text(x, "tag_name")); if (v == null || Json.Yes(x, "draft") || !test && Json.Yes(x, "prerelease") || best != null && v <= best.V) continue;
                foreach (object a in Json.List(x, "assets")) if (Json.Text(a, "name") == asset && Json.Text(a, "digest").StartsWith("sha256:") && Json.Text(a, "browser_download_url").StartsWith("https://github.com/jpzllkfl/Deskflip/releases/download/")) { best = new Found(); best.V = v; best.Url = Json.Text(a, "browser_download_url"); best.Digest = Json.Text(a, "digest").Substring(7).ToLowerInvariant(); }
            }
            return best;
        }
        public static Found Look() { string j = Sh.Run("curl", "-fsSL --proto =https --max-time 20 -H \"User-Agent: DeskFlip\" \"" + Api + "\"", null, 25000); Found f = j == null ? null : Newest(j, Program.Asset, Config.Exists && Config.Load().TestVersions); if (j == null) throw new IOException("Couldn't reach GitHub."); return f != null && f.V > Number(Program.Version) ? f : null; }
        // Returns the folder it was unpacked to.
        public static string Fetch(Found f)
        {
            string dir = Path.Combine(Config.Dir, "update"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); Program.Private(dir); string zip = Path.Combine(dir, "new.zip");
            if (Sh.Run("curl", "-fsSL --proto =https --max-time 600 -o \"" + zip + "\" \"" + f.Url + "\"", null, 610000) == null) throw new IOException("The download failed.");
            using (SHA256 h = SHA256.Create()) using (FileStream s = File.OpenRead(zip)) if (BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant() != f.Digest) { s.Close(); File.Delete(zip); throw new IOException("The download doesn't match what GitHub lists, so it was thrown away."); }
            if (Sh.Run("unzip", "-qo \"" + zip + "\" -d \"" + dir + "\"", null, 120000) == null) throw new IOException("It couldn't be unpacked. Is unzip installed?"); File.Delete(zip); return dir;
        }
        // Prints what happened. True if this copy should stop, so the new one can start.
        public static bool Now(Action<string> say) { Found f = Look(); if (f == null) { say("You have the newest version."); return false; } say("Getting " + f.V + "..."); string e = Program.Swap(Fetch(f)); if (e != "") { say(e); return false; } say("Updated to " + f.V + "."); return true; }
    }
}
