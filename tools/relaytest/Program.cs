using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nthplace;

// A stand-in headset written against the headset's real RelayCrypto.cs.
// Usage: relaytest <relay url> <secret>
// Exit code 0 when it got the brain's snapshot and an answer to a request.
static class Program
{
    static async Task<byte[]> Receive(ClientWebSocket ws, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];
        using (var message = new MemoryStream())
        {
            while (true)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                if (result.MessageType == WebSocketMessageType.Close) return null;
                message.Write(buffer, 0, result.Count);
                if (result.EndOfMessage) return message.ToArray();
            }
        }
    }

    static async Task<int> Main(string[] args)
    {
        string url = args[0].TrimEnd('/') + "/viewer/" + RelayCrypto.RoomOf(args[1]);
        using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        using (var ws = new ClientWebSocket())
        {
            await ws.ConnectAsync(new Uri(url), limit.Token);
            var viewer = new RelayCrypto.Viewer(args[1]);
            await ws.SendAsync(new ArraySegment<byte>(viewer.HelloFrame()), WebSocketMessageType.Binary, true, limit.Token);
            byte[] welcome = await Receive(ws, limit.Token);
            if (!viewer.Finish(welcome, out byte[] confirm)) { Console.WriteLine("FAIL the brain's proof did not check out"); return 1; }
            Console.WriteLine("ok   C# headset accepted the brain's proof");
            await ws.SendAsync(new ArraySegment<byte>(confirm), WebSocketMessageType.Binary, true, limit.Token);

            bool snapshot = false, report = false;
            await ws.SendAsync(new ArraySegment<byte>(viewer.Seal("{\"type\":\"report\",\"kind\":\"board\"}")), WebSocketMessageType.Binary, true, limit.Token);
            // A second message, with characters outside ASCII, checks the counter and the text encoding.
            await ws.SendAsync(new ArraySegment<byte>(viewer.Seal("{\"type\":\"report\",\"kind\":\"board\",\"agent\":\"café ✓\"}")), WebSocketMessageType.Binary, true, limit.Token);
            int reports = 0;
            while (!(snapshot && reports >= 2))
            {
                byte[] frame = await Receive(ws, limit.Token);
                if (frame == null) { Console.WriteLine("FAIL the connection closed early"); return 1; }
                string text = viewer.Open(frame, frame.Length);
                if (text == null) { Console.WriteLine("FAIL a frame from the brain did not open"); return 1; }
                if (text.Contains("\"type\":\"snapshot\"")) snapshot = true;
                if (text.Contains("\"type\":\"report\"")) reports++;
            }
            report = reports >= 2;
            Console.WriteLine("ok   C# headset read the brain's snapshot");
            Console.WriteLine("ok   two sealed requests from C# were answered");
            return snapshot && report ? 0 : 1;
        }
    }
}
