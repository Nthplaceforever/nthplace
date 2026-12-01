using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Nthplace
{
    // Keeps a WebSocket open to the brain and hands its messages to the main
    // thread. It finds the brain by itself, in this order:
    //
    //   1. This device. That is the brain when the app runs on the PC (Link),
    //      or when the headset is cabled with "adb reverse".
    //   2. The PC it was paired with before, over Wi-Fi.
    //   3. Any PC on the same network running Nthplace. The headset asks it to
    //      pair and shows a four-digit number; the user clicks Allow next to
    //      the same number on that PC. Nothing is typed in the headset.
    //
    // Status says, in plain words, what it is doing while not connected.
    public class BrainClient : MonoBehaviour
    {
        public string localUrl = "ws://127.0.0.1:4477/ws";
        public const int DefaultPort = 4477;

        const string HostKey = "nthplace.brainHost";
        const string PortKey = "nthplace.brainPort";
        const string TokenKey = "nthplace.brainToken";
        const string RelayKey = "nthplace.relay";        // where to reach the PC from outside, learned from the brain at home
        const string Discover = "NTHPLACE_DISCOVER";

        public bool Connected { get; private set; }
        public string Status => status;
        public event Action<BrainMessage> MessageReceived;
        public event Action<string> SpeechReceived; // the raw JSON of a "speech" message
        public event Action<string> ReportReceived; // the raw JSON of a "report" message
        public event Action<string> TeamReceived;   // the raw JSON of a "team" message
        public event Action<string> PackageReceived; // the raw JSON of a "package" message
        public event Action<string> RoomReceived;    // the raw JSON of a "rooms", "room", "room_problem" or "room_status" message
        public event Action<string> ReviewReceived;  // the raw JSON of a "review" or "review_changed" message
        public event Action<bool> ConnectionChanged;

        readonly ConcurrentQueue<string> inbox = new ConcurrentQueue<string>();
        readonly ConcurrentQueue<bool> connectionEvents = new ConcurrentQueue<bool>();
        readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();
        CancellationTokenSource cancel;
        volatile ClientWebSocket socket;

        // The relay (docs/relay.md): used when the paired PC does not answer
        // directly, which is what happens away from home.
        volatile string relayUrl = "";
        volatile bool relayOnly;                       // a test switch: skip the direct ways
        volatile RelayCrypto.Viewer relaySession;      // set while connected through the relay
        readonly ConcurrentQueue<byte[]> outbox = new ConcurrentQueue<byte[]>();
        readonly SemaphoreSlim outSignal = new SemaphoreSlim(0);
        public bool ThroughRelay => relaySession != null;

        [Serializable] class RelayNote { public string type; public string url; public bool only; }
        volatile string status = "Looking for the brain...";
        string deviceName = "headset";

        [Serializable] class DiscoveryReply { public int nthplace; public int port; public string name; }
        [Serializable] class PairRequest { public string type = "pair_request"; public string device; public string number; }
        [Serializable] class PairResult { public string type; public bool ok; public string token; public string reason; }

        class Found { public string host; public int port; public string name; }

        void OnEnable()
        {
            deviceName = SystemInfo.deviceModel;
            StartLoop();
        }

        void OnDisable()
        {
            StopLoop();
            Connected = false;
        }

        // Forget the paired PC and look for one again (Ctrl+P).
        public void PairAgain()
        {
            StopLoop();
            PlayerPrefs.DeleteKey(HostKey);
            PlayerPrefs.DeleteKey(PortKey);
            PlayerPrefs.DeleteKey(TokenKey);
            PlayerPrefs.Save();
            connectionEvents.Enqueue(false);
            status = "Looking for Nthplace on your Wi-Fi...";
            StartLoop();
        }

        // The relay's address: what the brain told us at home, unless a file in
        // the app's own folder says otherwise (for testing: {"url": "...", "only": true}).
        void LoadRelay()
        {
            relayUrl = PlayerPrefs.GetString(RelayKey, "");
            relayOnly = false;
            try
            {
                string file = Path.Combine(Application.persistentDataPath, "relay.json");
                if (File.Exists(file))
                {
                    RelayNote note = JsonUtility.FromJson<RelayNote>(File.ReadAllText(file));
                    if (note != null && !string.IsNullOrEmpty(note.url)) { relayUrl = note.url; relayOnly = note.only; }
                }
            }
            catch (Exception) { }
        }

        void StartLoop()
        {
            LoadRelay();
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            string host = PlayerPrefs.GetString(HostKey, "");
            int port = PlayerPrefs.GetInt(PortKey, DefaultPort);
            string secret = PlayerPrefs.GetString(TokenKey, "");
            string localSecret = LocalSecret() ?? (secret.Length > 0 ? secret : null);
            Task.Run(() => Run(host, port, secret, localSecret, token));
        }

        void StopLoop()
        {
            cancel?.Cancel();
            try { socket?.Abort(); } catch { }
        }

        // When the app runs on the PC itself (the editor, or over Link), the brain is
        // on the same machine and its secret is in the user's own Nthplace folder.
        static string LocalSecret()
        {
#if UNITY_EDITOR || UNITY_STANDALONE
            try
            {
                // The settings folder, as the brain finds it (brain/src/store.ts): a PC set up
                // before the rename keeps ~/.orrery.
                string home = Environment.GetEnvironmentVariable("NTHPLACE_HOME");
                if (string.IsNullOrEmpty(home)) home = Environment.GetEnvironmentVariable("ORRERY_HOME");
                if (string.IsNullOrEmpty(home))
                {
                    string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    string now = Path.Combine(profile, ".nthplace"), before = Path.Combine(profile, ".orrery");
                    home = !Directory.Exists(now) && Directory.Exists(before) ? before : now;
                }
                string text = File.ReadAllText(Path.Combine(home, "config.json"));
                var match = System.Text.RegularExpressions.Regex.Match(text, "\"token\"\\s*:\\s*\"([A-Za-z0-9]+)\"");
                if (match.Success) return match.Groups[1].Value;
            }
            catch (Exception) { }
#endif
            return null;
        }

        async Task Run(string host, int port, string secret, string localSecret, CancellationToken token)
        {
            int pairedFailures = 0;
            bool declined = false;
            var random = new System.Random();

            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (relayOnly && relayUrl.Length > 0 && secret.Length > 0)
                    {
                        status = "Reaching your PC through the relay...";
                        if (!await RelaySession(relayUrl, secret, 8000, token))
                        {
                            status = "Cannot reach your PC through the relay.\nIs the PC on, with Nthplace running?";
                            await Task.Delay(3000, token);
                        }
                        continue;
                    }

                    // 1. This device.
                    if (await Session(localUrl, localSecret, 1000, token)) continue;

                    // 2. The PC paired before.
                    bool paired = host.Length > 0 && secret.Length > 0;
                    if (paired)
                    {
                        if (await Session($"ws://{host}:{port}/ws", secret, 3000, token)) { pairedFailures = 0; continue; }
                        pairedFailures++;

                        // 2b. Not at home: the same PC, through the relay.
                        string relay = relayUrl;
                        if (relay.Length > 0)
                        {
                            status = "Reaching your PC through the relay...";
                            if (await RelaySession(relay, secret, 8000, token)) { pairedFailures = 0; continue; }
                        }
                    }

                    // 3. Look on the network, and ask to pair if needed.
                    if (declined)
                    {
                        status = "The PC declined this headset.\nPress Ctrl+P to ask again.";
                    }
                    else if (!paired || pairedFailures >= 2)
                    {
                        if (!paired) status = "Looking for Nthplace on your Wi-Fi...";
                        Found found = await Find(2000, token);
                        if (found == null)
                        {
                            status = paired
                                ? "Cannot reach Nthplace on your PC.\nOn the PC, double-click Nthplace.cmd."
                                : "No Nthplace found on this Wi-Fi.\nOn the PC, double-click Nthplace.cmd.";
                        }
                        else
                        {
                            // Already paired, but the PC's address changed: no need to ask again.
                            if (paired && (found.host != host || found.port != port)
                                && await Session($"ws://{found.host}:{found.port}/ws", secret, 3000, token))
                            {
                                host = found.host; port = found.port; pairedFailures = 0;
                                Save(host, port, secret);
                                continue;
                            }

                            string number = random.Next(0, 10000).ToString("D4");
                            status = $"Found Nthplace on {found.name}.\nOn that PC, click Allow next to the number  {number}";
                            PairResult result = await AskToPair(found, number, token);
                            if (result != null && result.ok && !string.IsNullOrEmpty(result.token))
                            {
                                host = found.host; port = found.port; secret = result.token; pairedFailures = 0;
                                Save(host, port, secret);
                                status = "Paired. Connecting...";
                                continue;
                            }
                            if (result != null && result.reason != null && result.reason.Contains("declined")) declined = true;
                            else status = "Pairing did not finish. Trying again...";
                        }
                    }
                    else
                    {
                        status = "Connecting to Nthplace on your PC...";
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception e) { status = "Connection problem: " + e.Message; }

                try { await Task.Delay(2000, token); } catch { return; }
            }
        }

        void Save(string host, int port, string secret)
        {
            mainThread.Enqueue(() =>
            {
                PlayerPrefs.SetString(HostKey, host);
                PlayerPrefs.SetInt(PortKey, port);
                PlayerPrefs.SetString(TokenKey, secret);
                PlayerPrefs.Save();
            });
        }

        // Connects and stays connected until the link drops. False if it could
        // not connect at all.
        async Task<bool> Session(string url, string secret, int connectTimeoutMs, CancellationToken token)
        {
            var buffer = new byte[64 * 1024];
            using (var ws = new ClientWebSocket())
            {
                try
                {
                    if (secret != null) ws.Options.SetRequestHeader("X-Nthplace-Token", secret);
                    // An address that does not answer would otherwise hang for a long time.
                    using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        connectTimeout.CancelAfter(connectTimeoutMs);
                        await ws.ConnectAsync(new Uri(url), connectTimeout.Token);
                    }
                }
                catch (Exception) when (!token.IsCancellationRequested) { return false; }

                socket = ws;
                connectionEvents.Enqueue(true);
                try
                {
                    using (var message = new MemoryStream())
                    {
                        while (ws.State == WebSocketState.Open)
                        {
                            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                            if (result.MessageType == WebSocketMessageType.Close) break;
                            message.Write(buffer, 0, result.Count);
                            if (!result.EndOfMessage) continue;
                            inbox.Enqueue(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                            message.SetLength(0);
                        }
                    }
                }
                catch (Exception) when (!token.IsCancellationRequested) { /* dropped: the caller reconnects */ }
                finally
                {
                    socket = null;
                    connectionEvents.Enqueue(false);
                    status = "Lost the connection. Reconnecting...";
                }
                return true;
            }
        }

        static async Task<byte[]> ReceiveFrame(ClientWebSocket ws, byte[] buffer, MemoryStream message, CancellationToken token)
        {
            message.SetLength(0);
            while (true)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                if (result.MessageType == WebSocketMessageType.Close) return null;
                message.Write(buffer, 0, result.Count);
                if (result.EndOfMessage) return message.ToArray();
            }
        }

        // The same as Session, but through the relay: both ends first prove they
        // hold the pairing secret, and every message after that is sealed. False
        // if it could not connect or the other end is not our PC.
        async Task<bool> RelaySession(string relay, string secret, int connectTimeoutMs, CancellationToken token)
        {
            var buffer = new byte[64 * 1024];
            using (var ws = new ClientWebSocket())
            using (var message = new MemoryStream())
            {
                var viewer = new RelayCrypto.Viewer(secret);
                try
                {
                    using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        limit.CancelAfter(connectTimeoutMs);
                        await ws.ConnectAsync(new Uri(relay.TrimEnd('/') + "/viewer/" + RelayCrypto.RoomOf(secret)), limit.Token);
                        await ws.SendAsync(new ArraySegment<byte>(viewer.HelloFrame()), WebSocketMessageType.Binary, true, limit.Token);
                        byte[] welcome = await ReceiveFrame(ws, buffer, message, limit.Token);
                        if (!viewer.Finish(welcome, out byte[] confirm)) return false; // not our PC
                        await ws.SendAsync(new ArraySegment<byte>(confirm), WebSocketMessageType.Binary, true, limit.Token);
                    }
                }
                catch (Exception) when (!token.IsCancellationRequested) { return false; }

                while (outbox.TryDequeue(out _)) { }
                relaySession = viewer;
                socket = ws;
                connectionEvents.Enqueue(true);
                using (var stop = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    // Sealed frames carry a counter, so they must leave in the order they were sealed.
                    Task pump = Task.Run(async () =>
                    {
                        try
                        {
                            while (ws.State == WebSocketState.Open)
                            {
                                await outSignal.WaitAsync(stop.Token);
                                while (outbox.TryDequeue(out byte[] frame))
                                    await ws.SendAsync(new ArraySegment<byte>(frame), WebSocketMessageType.Binary, true, stop.Token);
                            }
                        }
                        catch (Exception) { }
                    });
                    try
                    {
                        while (ws.State == WebSocketState.Open)
                        {
                            byte[] frame = await ReceiveFrame(ws, buffer, message, token);
                            if (frame == null) break;
                            string text = viewer.Open(frame, frame.Length);
                            if (text == null) break; // changed on the way, or out of order: drop the link
                            inbox.Enqueue(text);
                        }
                    }
                    catch (Exception) when (!token.IsCancellationRequested) { /* dropped: the caller reconnects */ }
                    finally
                    {
                        relaySession = null;
                        socket = null;
                        stop.Cancel();
                        connectionEvents.Enqueue(false);
                        status = "Lost the connection. Reconnecting...";
                    }
                }
                return true;
            }
        }

        // Shouts on the local network and waits for an Nthplace brain to answer.
        async Task<Found> Find(int waitMs, CancellationToken token)
        {
            using (var udp = new UdpClient(AddressFamily.InterNetwork))
            {
                udp.EnableBroadcast = true;
                byte[] hello = Encoding.UTF8.GetBytes(Discover);
                try { await udp.SendAsync(hello, hello.Length, new IPEndPoint(IPAddress.Broadcast, DefaultPort)); } catch { }
                try
                {
                    // Also the broadcast address of this network, which some routers prefer.
                    using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                    {
                        probe.Connect("10.255.255.255", 65530); // sends nothing; just picks the Wi-Fi address
                        byte[] mine = ((IPEndPoint)probe.LocalEndPoint).Address.GetAddressBytes();
                        mine[3] = 255;
                        await udp.SendAsync(hello, hello.Length, new IPEndPoint(new IPAddress(mine), DefaultPort));
                    }
                }
                catch { }

                Task<UdpReceiveResult> receive = udp.ReceiveAsync();
                if (await Task.WhenAny(receive, Task.Delay(waitMs, token)) != receive) return null;
                UdpReceiveResult answer = await receive;
                DiscoveryReply reply;
                try { reply = JsonUtility.FromJson<DiscoveryReply>(Encoding.UTF8.GetString(answer.Buffer)); }
                catch { return null; }
                if (reply == null || reply.nthplace != 1) return null;
                return new Found
                {
                    host = answer.RemoteEndPoint.Address.ToString(),
                    port = reply.port > 0 ? reply.port : DefaultPort,
                    name = string.IsNullOrEmpty(reply.name) ? "your PC" : reply.name,
                };
            }
        }

        // Asks the PC to let this headset in, and waits for the user's answer there.
        async Task<PairResult> AskToPair(Found found, string number, CancellationToken token)
        {
            using (var ws = new ClientWebSocket())
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                try
                {
                    limit.CancelAfter(130000);
                    await ws.ConnectAsync(new Uri($"ws://{found.host}:{found.port}/pair"), limit.Token);
                    string request = JsonUtility.ToJson(new PairRequest { device = deviceName, number = number });
                    await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(request)), WebSocketMessageType.Text, true, limit.Token);
                    var buffer = new byte[4096];
                    var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), limit.Token);
                    if (result.MessageType != WebSocketMessageType.Text) return null;
                    return JsonUtility.FromJson<PairResult>(Encoding.UTF8.GetString(buffer, 0, result.Count));
                }
                catch (Exception) when (!token.IsCancellationRequested) { return null; }
            }
        }

        void Update()
        {
            while (mainThread.TryDequeue(out Action action)) action();
            while (connectionEvents.TryDequeue(out bool connected))
            {
                if (connected == Connected) continue;
                Connected = connected;
                ConnectionChanged?.Invoke(connected);
            }
            // Bounded per frame so a burst of output cannot stall a frame in VR.
            for (int i = 0; i < 300 && inbox.TryDequeue(out string json); i++)
            {
                // Sound arrives as a large block of audio. It goes to whoever asked
                // for the raw text and is not parsed as an ordinary message.
                if (json.StartsWith("{\"type\":\"speech\"", StringComparison.Ordinal))
                {
                    SpeechReceived?.Invoke(json);
                    continue;
                }
                if (json.StartsWith("{\"type\":\"report\"", StringComparison.Ordinal))
                {
                    ReportReceived?.Invoke(json);
                    continue;
                }
                if (json.StartsWith("{\"type\":\"relay\"", StringComparison.Ordinal))
                {
                    // The brain says where it can be reached from outside. Remember it.
                    try
                    {
                        RelayNote note = JsonUtility.FromJson<RelayNote>(json);
                        if (note != null && !string.IsNullOrEmpty(note.url) && note.url != PlayerPrefs.GetString(RelayKey, ""))
                        {
                            PlayerPrefs.SetString(RelayKey, note.url);
                            PlayerPrefs.Save();
                            if (!relayOnly) relayUrl = note.url;
                        }
                    }
                    catch (Exception) { }
                    continue;
                }
                if (json.StartsWith("{\"type\":\"team\"", StringComparison.Ordinal))
                {
                    TeamReceived?.Invoke(json);
                    continue;
                }
                // review (the queue's cards) and review_changed: ReviewQueue reads them.
                if (json.StartsWith("{\"type\":\"review", StringComparison.Ordinal))
                {
                    ReviewReceived?.Invoke(json);
                    continue;
                }
                if (json.StartsWith("{\"type\":\"package\"", StringComparison.Ordinal))
                {
                    PackageReceived?.Invoke(json);
                    continue;
                }
                // rooms, room, room_problem, room_status: a recipe can be large, and
                // RoomLink reads them.
                if (json.StartsWith("{\"type\":\"room", StringComparison.Ordinal))
                {
                    RoomReceived?.Invoke(json);
                    continue;
                }
                BrainMessage message;
                try { message = JsonUtility.FromJson<BrainMessage>(json); }
                catch (Exception e) { Debug.LogWarning("[Nthplace] Bad message from brain: " + e.Message); continue; }
                if (message != null) MessageReceived?.Invoke(message);
            }
        }

        // Viewer-to-brain messages (prompt, approval, cancel) as JSON text.
        public void Send(string json)
        {
            var ws = socket;
            if (ws == null || ws.State != WebSocketState.Open) return;
            RelayCrypto.Viewer viewer = relaySession;
            if (viewer != null)
            {
                lock (viewer) { outbox.Enqueue(viewer.Seal(json)); }
                outSignal.Release();
                return;
            }
            var bytes = new ArraySegment<byte>(Encoding.UTF8.GetBytes(json));
            ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
    }
}
