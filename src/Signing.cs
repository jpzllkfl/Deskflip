// Signing releases. The key lives on the developer's own PC and nowhere else, so breaking into GitHub isn't enough
// to put a program on anyone's computer. Open with:  DeskFlip.exe /signing
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DeskFlip
{
    static class Signing
    {
        public static string KeyFile { get { return Path.Combine(Config.Dir, "signing.key"); } }
        public static bool HasKey { get { return File.Exists(KeyFile); } }
        public static byte[] Statement(string version, string sha) { return Encoding.UTF8.GetBytes("DeskFlip release\n" + version + "\n" + sha.ToLowerInvariant() + "\n"); }
        public static void Store(string xml) { Directory.CreateDirectory(Config.Dir); File.WriteAllBytes(KeyFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(xml), null, DataProtectionScope.CurrentUser)); }
        public static string Key() { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), null, DataProtectionScope.CurrentUser)); }

        // A backup that's no use without its code.
        static byte[] KeyFrom(string code, byte[] salt) { using (Rfc2898DeriveBytes k = new Rfc2898DeriveBytes(Config.NormalizeCode(code), salt, 200000)) return k.GetBytes(64); }
        static byte[] Half(byte[] b, int i) { byte[] h = new byte[32]; Buffer.BlockCopy(b, i * 32, h, 0, 32); return h; }
        public static string Backup(string xml, string code)
        {
            byte[] salt = new byte[16], iv = new byte[16]; using (RandomNumberGenerator g = RandomNumberGenerator.Create()) { g.GetBytes(salt); g.GetBytes(iv); } byte[] k = KeyFrom(code, salt), ct;
            using (Aes a = Aes.Create()) { a.Key = Half(k, 0); a.IV = iv; using (ICryptoTransform t = a.CreateEncryptor()) { byte[] p = Encoding.UTF8.GetBytes(xml); ct = t.TransformFinalBlock(p, 0, p.Length); } }
            MemoryStream m = new MemoryStream(); m.Write(salt, 0, 16); m.Write(iv, 0, 16); m.Write(ct, 0, ct.Length); byte[] body = m.ToArray(), mac; using (HMACSHA256 h = new HMACSHA256(Half(k, 1))) mac = h.ComputeHash(body);
            return "DeskFlip signing key, locked with its recovery code\r\n" + Convert.ToBase64String(mac) + "\r\n" + Convert.ToBase64String(body) + "\r\n";
        }
        public static string Restore(string file, string code)
        {
            string[] l = file.Replace("\r", "").Split('\n'); if (l.Length < 3) throw new IOException("That isn't a signing key backup."); byte[] mac, body; try { mac = Convert.FromBase64String(l[1]); body = Convert.FromBase64String(l[2]); } catch { throw new IOException("That isn't a signing key backup."); }
            byte[] salt = new byte[16], iv = new byte[16]; Buffer.BlockCopy(body, 0, salt, 0, 16); Buffer.BlockCopy(body, 16, iv, 0, 16); byte[] k = KeyFrom(code, salt); using (HMACSHA256 h = new HMACSHA256(Half(k, 1))) if (!SecureChannel.SameBytes(mac, h.ComputeHash(body))) throw new IOException("The recovery code doesn't fit this backup.");
            using (Aes a = Aes.Create()) { a.Key = Half(k, 0); a.IV = iv; using (ICryptoTransform t = a.CreateDecryptor()) return Encoding.UTF8.GetString(t.TransformFinalBlock(body, 32, body.Length - 32)); }
        }
    }

    class SigningForm : Canvas
    {
        string note = "", code = ""; bool busy; Updater.Release rel; readonly TextBox entry = new TextBox(); bool restoring;
        public SigningForm() : base(620, 520)
        {
            Text = "DeskFlip signing"; entry.BorderStyle = BorderStyle.None; entry.BackColor = Theme.Panel; entry.ForeColor = Theme.Text; entry.Font = F(16); entry.CharacterCasing = CharacterCasing.Upper; entry.Location = new Point((int)(50 * K), (int)(212 * K)); entry.Width = (int)(520 * K); entry.Visible = false; Controls.Add(entry); Look();
        }
        void Bg(Action a) { if (busy) return; busy = true; Invalidate(); Later.Do(delegate { try { a(); } catch (Exception e) { note = e.Message; } busy = false; try { BeginInvoke((Action)Invalidate); } catch { } }); }
        void Look() { if (Signing.HasKey) Bg(delegate { rel = null; List<Updater.Release> l = Updater.Releases(); foreach (Updater.Release r in l) if (rel == null || r.Version > rel.Version) rel = r; note = ""; }); }
        protected override void Paint_()
        {
            Text_("Sign releases", R(32, 24, 500, 36), 25, Theme.Text, true); Wrap("Installed copies refuse any update that isn't signed with this key. Keep it on this PC, never on GitHub.", R(32, 62, 556, 44), 13.5f, Theme.Muted);
            if (code != "")
            {
                Text_("Write this recovery code down", R(32, 126, 556, 26), 17, Theme.Text, true); Wrap("The backup you just saved can't be opened without it, and it won't be shown again. If you lose the key and can't restore it, every PC has to be updated by hand.", R(32, 154, 556, 60), 13.5f, Theme.Muted);
                Surface(R(32, 226, 556, 64)); Text_(Config.Grouped(Config.NormalizeCode(code)), R(32, 226, 556, 64), 24, Theme.Text, true, Mid); Button("I've written it down", R(32, 310, 190, 40), delegate { code = ""; Look(); }, true); return;
            }
            if (!Signing.HasKey)
            {
                Text_(restoring ? "Recovery code" : "No signing key on this PC", R(32, 126, 556, 26), 17, Theme.Text, true);
                if (restoring) { Wrap("Type the code you wrote down, then pick the backup file.", R(32, 154, 556, 30), 13.5f, Theme.Muted); Box(R(32, 198, 556, 48), Theme.Panel, 10, Theme.Line); Button("Choose the backup", R(32, 262, 170, 40), Restore, true); Button("Cancel", R(212, 262, 90, 40), delegate { restoring = entry.Visible = false; }); }
                else { Wrap("Create one the first time. If you already have a backup, restore it instead, or updates signed with the new key will be refused.", R(32, 154, 556, 44), 13.5f, Theme.Muted); Button("Create a key", R(32, 212, 150, 40), Create, true, !busy); Button("Restore a backup", R(192, 212, 160, 40), delegate { restoring = entry.Visible = true; entry.Focus(); }); }
            }
            else
            {
                string pub = Identity.Public(Signing.Key()); bool used = Updater.SignKey == pub; Surface(R(32, 122, 556, 126)); Text_(used ? "This key protects your updates" : Updater.SignKey == "" ? "Key ready. DeskFlip doesn't ask for it yet" : "This isn't the key DeskFlip expects", R(52, 136, 516, 26), 16, used || Updater.SignKey == "" ? Theme.Text : Theme.Warn, true);
                Wrap(used ? "Copies from version " + Updater.Version + " on only accept updates signed with it." : Updater.SignKey == "" ? "Copy the public half and put it in src/Update.cs as SignKey. From the release that contains it, only signed updates install." : "Restore the right one from your backup.", R(52, 162, 516, 40), 13, Theme.Muted);
                ButtonAt("Copy the public half", 52, 202, delegate { Clipboard.SetText(pub); note = "Copied. This half is safe to share."; }); ButtonAt("Save a backup", 52 + Measure("Copy the public half", 13.5f, true) + 38, 202, SaveBackup);
                Surface(R(32, 264, 556, 126)); if (rel == null) Text_(busy ? "Looking for releases..." : "No release to sign", R(52, 278, 516, 26), 16, Theme.Muted, true);
                else
                {
                    Text_((rel.Test ? "Test version " : "Version ") + rel.Version + (rel.Signature != "" ? " is signed" : rel.Url == "" ? " is still being built" : " needs your signature"), R(52, 278, 516, 26), 16, Theme.Text, true); Text_("Published " + rel.When + (rel.Digest.Length > 20 ? ", ending " + rel.Digest.Substring(rel.Digest.Length - 8) : ""), R(52, 304, 516, 22), 13, Theme.Muted);
                    if (rel.Signature == "" && rel.Url != "") ButtonAt("Sign it", 52, 338, Sign, true, !busy); else ButtonAt("Look again", 52, 338, Look, false, !busy);
                }
            }
            Wrap(note, R(32, 412, 556, 80), 13.5f, Theme.Text);
        }
        void Create() { using (SaveFileDialog d = new SaveFileDialog()) { d.Title = "Save a backup of the new key, on a USB stick if you can"; d.FileName = "DeskFlip signing key backup.txt"; if (d.ShowDialog() != DialogResult.OK) return; string f = d.FileName; Bg(delegate { string xml = Identity.Create(3072), c = Config.NewPairingCode(); File.WriteAllText(f, Signing.Backup(xml, c)); Signing.Store(xml); code = c; note = ""; }); } }
        void SaveBackup() { using (SaveFileDialog d = new SaveFileDialog()) { d.FileName = "DeskFlip signing key backup.txt"; if (d.ShowDialog() != DialogResult.OK) return; string f = d.FileName; Bg(delegate { string c = Config.NewPairingCode(); File.WriteAllText(f, Signing.Backup(Signing.Key(), c)); code = c; }); } }
        void Restore() { using (OpenFileDialog d = new OpenFileDialog()) { if (d.ShowDialog() != DialogResult.OK) return; try { string xml = Signing.Restore(File.ReadAllText(d.FileName), entry.Text); Signing.Store(xml); restoring = entry.Visible = false; entry.Text = ""; note = "Restored."; Look(); } catch (Exception e) { note = e.Message; } Invalidate(); } }
        void Sign()
        {
            Updater.Release r = rel; Bg(delegate
            {
                byte[] zip = Updater.Fetch(r.Url, 60000000); string sha; using (SHA256 h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(zip)).Replace("-", "").ToLowerInvariant(); if ("sha256:" + sha != r.Digest.ToLowerInvariant()) throw new IOException("The download doesn't match what GitHub lists. Don't sign this one.");
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "DeskFlip.zip.sig"); File.WriteAllText(f, Convert.ToBase64String(Identity.Sign(Signing.Key(), Signing.Statement(r.Version.ToString(), sha))));
                Process.Start("explorer.exe", "/select,\"" + f + "\""); Process.Start("https://github.com/" + Updater.Repo + "/releases/edit/" + r.Tag); note = "Signed. On the page that just opened, drag DeskFlip.zip.sig from the folder into \"Attach binaries\", then choose Update release.";
            });
        }
    }
}
