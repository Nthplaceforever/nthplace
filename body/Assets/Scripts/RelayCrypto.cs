using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Nthplace
{
    // The headset's half of the end-to-end encryption used when it reaches its
    // PC through the relay (docs/relay.md). It must agree byte for byte with
    // brain/src/relaycrypto.ts; tools/relaytest checks that it does.
    //
    // Everything is derived from the secret the headset got when it was paired.
    // The secret itself is never sent. See the TypeScript file for the design.
    //
    // This file uses nothing from Unity, so it can be compiled and tested on
    // the PC as well.
    public static class RelayCrypto
    {
        const byte Hello = 0x01, Welcome = 0x02, Confirm = 0x03, Data = 0x10;

        static byte[] Hmac(byte[] key, params byte[][] parts)
        {
            using (var h = new HMACSHA256(key))
            using (var all = new MemoryStream())
            {
                foreach (byte[] part in parts) all.Write(part, 0, part.Length);
                return h.ComputeHash(all.ToArray());
            }
        }

        static byte[] Text(string s) { return Encoding.UTF8.GetBytes(s); }

        static bool Same(byte[] a, int offset, byte[] b)
        {
            if (a.Length - offset != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < b.Length; i++) diff |= a[offset + i] ^ b[i];
            return diff == 0;
        }

        // The name of this pairing's room at the relay.
        public static string RoomOf(string secret)
        {
            byte[] hash = Hmac(Text(secret), Text("orrery relay room v1"));
            var sb = new StringBuilder(32);
            for (int i = 0; i < 16; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }

        // One connection's worth of state on the headset's side.
        public class Viewer
        {
            readonly byte[] macBase, encBase, nonceV = new byte[16];
            byte[] encKey, macKey;
            ulong sent, received;

            public Viewer(string secret)
            {
                macBase = Hmac(Text(secret), Text("orrery relay mac v1"));
                encBase = Hmac(Text(secret), Text("orrery relay enc v1"));
                using (var random = RandomNumberGenerator.Create()) random.GetBytes(nonceV);
            }

            // The first frame to send.
            public byte[] HelloFrame()
            {
                var frame = new byte[17];
                frame[0] = Hello;
                Buffer.BlockCopy(nonceV, 0, frame, 1, 16);
                return frame;
            }

            // Checks that the other end is the brain that holds the secret. If
            // it is, `confirm` is the frame to send back and the session is ready.
            public bool Finish(byte[] welcome, out byte[] confirm)
            {
                confirm = null;
                if (welcome == null || welcome.Length != 49 || welcome[0] != Welcome) return false;
                var nonceB = new byte[16];
                Buffer.BlockCopy(welcome, 1, nonceB, 0, 16);
                if (!Same(welcome, 17, Hmac(macBase, Text("b"), nonceV, nonceB))) return false;
                byte[] proof = Hmac(macBase, Text("v"), nonceV, nonceB);
                confirm = new byte[33];
                confirm[0] = Confirm;
                Buffer.BlockCopy(proof, 0, confirm, 1, 32);
                encKey = Hmac(encBase, nonceV, nonceB);
                macKey = Hmac(macBase, Text("s"), nonceV, nonceB);
                return true;
            }

            static byte[] Counter(ulong n)
            {
                var b = new byte[8];
                for (int i = 7; i >= 0; i--) { b[i] = (byte)(n & 0xff); n >>= 8; }
                return b;
            }

            // Seals one message. Frames must be sent in the order they were sealed.
            public byte[] Seal(string text)
            {
                byte[] iv = new byte[16], body;
                using (var random = RandomNumberGenerator.Create()) random.GetBytes(iv);
                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    aes.Key = encKey;
                    aes.IV = iv;
                    byte[] plain = Text(text);
                    using (ICryptoTransform encryptor = aes.CreateEncryptor()) body = encryptor.TransformFinalBlock(plain, 0, plain.Length);
                }
                byte[] count = Counter(sent++);
                byte[] tag = Hmac(macKey, Text("V"), count, iv, body);
                var frame = new byte[1 + 8 + 16 + body.Length + 32];
                frame[0] = Data;
                Buffer.BlockCopy(count, 0, frame, 1, 8);
                Buffer.BlockCopy(iv, 0, frame, 9, 16);
                Buffer.BlockCopy(body, 0, frame, 25, body.Length);
                Buffer.BlockCopy(tag, 0, frame, 25 + body.Length, 32);
                return frame;
            }

            // Opens one frame from the brain. Null if it is not the next frame,
            // was changed on the way, or is not from this session; the
            // connection should then be dropped.
            public string Open(byte[] frame, int length)
            {
                if (length < 1 + 8 + 16 + 16 + 32 || frame[0] != Data) return null;
                int bodyLength = length - 57;
                var count = new byte[8];
                var iv = new byte[16];
                var body = new byte[bodyLength];
                var tag = new byte[32];
                Buffer.BlockCopy(frame, 1, count, 0, 8);
                Buffer.BlockCopy(frame, 9, iv, 0, 16);
                Buffer.BlockCopy(frame, 25, body, 0, bodyLength);
                Buffer.BlockCopy(frame, 25 + bodyLength, tag, 0, 32);
                if (!Same(count, 0, Counter(received))) return null;
                if (!Same(tag, 0, Hmac(macKey, Text("B"), count, iv, body))) return null;
                received++;
                try
                {
                    using (var aes = Aes.Create())
                    {
                        aes.Mode = CipherMode.CBC;
                        aes.Padding = PaddingMode.PKCS7;
                        aes.Key = encKey;
                        aes.IV = iv;
                        using (ICryptoTransform decryptor = aes.CreateDecryptor())
                            return Encoding.UTF8.GetString(decryptor.TransformFinalBlock(body, 0, body.Length));
                    }
                }
                catch (CryptographicException) { return null; }
            }
        }
    }
}
