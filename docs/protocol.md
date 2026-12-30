# The connection between PCs

For anyone writing DeskFlip for another system. `src/Link.cs`, `src/Trust.cs`, `src/Tail.cs`, `src/Config.cs`, `src/Layout.cs` and the shared half of `src/Monitors.cs` build without Windows, and are the reference. `lite/Lite.cs` with `linux/Linux.cs` is a small, complete example of what goes around them.

**Finding each other.** Every 3 seconds each PC broadcasts a UDP packet on port 47800: 32 bytes of HMAC-SHA256, then `DFB1|name|port`. The key is PBKDF2 of the pairing code (SHA-1, 50,000 rounds, salt `DeskFlip.v1.link`, 32 bytes). The PC whose name sorts first makes the TCP connection.

**Encrypting.** Each side sends `DFL4` and 32 random bytes. Four keys come from HMAC-SHA256 of the master key over a label (`enc>`, `mac>`, `enc<`, `mac<`), the caller's 36 bytes and the listener's 36 bytes. A frame is a 4-byte length, then a 16-byte IV with AES-256-CBC data, then HMAC-SHA256 over an 8-byte counter and those bytes. Over Tailscale the caller first sends `DFT1`, both sides exchange 32 random bytes, and the master key is their SHA-256.

**Proving who's there.** Both sides send `Hello`: name, whether the keyboard is here, monitors, layout version, port, app version, network card addresses, then an RSA public key and a signature. What's signed is a value derived from this one connection plus `D` for the caller or `L` for the listener. A PC's identity is the SHA-256 of its public key.

**Being let in.** When a side is willing, it sends `Ready`. Nothing else counts until both have.

**Messages.** The first byte is the type, from the `Msg` list in `Link.cs`. Numbers are little-endian. Text is UTF-8 with a 7-bit length, as .NET's `BinaryWriter` writes it. A PC ignores types it doesn't know and extra bytes at the end, so both can be added without a new version of the protocol. Changing what's there needs a new tag in place of `DFL4`.

**Big things** travel on separate connections that start with `BulkHello`: windows, files and clipboard, and sound.

A useful first version handles `Hello`, `Ready`, `Scene` (who's on which monitor, and which input to select), `Focus`, `Key`, `Move`, `Button`, `Wheel`, `Release` and `Cross`. Keys are sent as Windows virtual keys with set 1 scan codes.
