# Releasing

1. Set the version in `src/Update.cs` and describe it in `CHANGELOG.md`.
2. On GitHub, open **Actions**, **Build**, **Run workflow**, and leave **Who gets it** on **testers**. It builds, tests and publishes a test version, which only reaches PCs with **Try versions early** switched on in Settings.
3. If signing is on, sign it (below). Until then, installed copies say the new version is waiting to be signed.
4. After it has held up for a few days, run **Release to everyone** from the Actions page. The same files go to everybody; nothing is built again. For something urgent, choose **everyone** in step 2.

## Signing

Without signing, anyone who gets into the GitHub account can send a program to every PC. With it, they also need a key that exists only on your own PC.

**Turning it on, once:**

1. On the PC that will hold the key, press Win+R and run `"C:\Program Files\DeskFlip\DeskFlip.exe" /signing`.
2. Choose **Create a key**. Save the backup somewhere other than that PC, such as a USB stick, and write down the recovery code. Keep the two apart.
3. Choose **Copy the public half** and put it between the quotes of `SignKey` in `src/Update.cs`. The public half isn't secret.
4. Release that version as usual. It's the last one that installs without a signature.

**For each release after that:** the PC with the key says when one is waiting. Open the same window and choose **Sign it**. It downloads the release, checks it, and saves `DeskFlip.zip.sig` in your Downloads folder. Add that file to the release page it opens, and choose **Update release**. Then run **Check updating** from the Actions page if you like.

Signing says "I published this". It doesn't check the code, so sign only releases you started yourself.

**If the key is lost,** restore it from the backup. Without a backup, make a new key, release a version containing it, and run `Install.cmd` by hand on every PC.

This is separate from a code-signing certificate, which would stop Windows warning about an unknown publisher.
