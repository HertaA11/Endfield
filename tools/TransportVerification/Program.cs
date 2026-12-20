using System.Text;
using System.Text.Json;
using Campofinale.Crypto;
using Campofinale.Network;
using Campofinale.Protocol;
using Google.Protobuf;
using MongoDB.Driver;

string root = Path.GetFullPath(args[0]);
if (args.Length > 1 && args[1] == "--teams")
{
    try { await TeamChecks.Run(); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Length > 1 && args[1] == "--inspect-story")
{
    using var inspectionConfig = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "run", "server_config.json")));
    var inspectionMongo = inspectionConfig.RootElement.GetProperty("mongoDatabase");
    var inspectionDatabase = new MongoDB.Driver.MongoClient(inspectionMongo.GetProperty("uri").GetString())
        .GetDatabase(inspectionMongo.GetProperty("collection").GetString());
    var inspectionPlayers = inspectionDatabase.GetCollection<MongoDB.Bson.BsonDocument>("players");
    string inspectionUid = args.Length > 2 ? args[2] : "172000001";
    if (inspectionUid != "172000001" && inspectionUid != "91721720000001000")
        throw new InvalidOperationException("Inspection is limited to the configured story accounts.");
    var inspectionPlayer = MongoDB.Driver.IMongoCollectionExtensions.Find(inspectionPlayers,
        new MongoDB.Bson.BsonDocument("accountId", inspectionUid), null).FirstOrDefault();
    if (inspectionPlayer == null) throw new InvalidDataException("Story account has no saved player.");
    foreach (string inspectionField in new[] { "_id", "position", "rotation", "gender", "roleCreationCompleted", "nickname", "curSceneNumId", "teamIndex", "teams", "totalGuidCount", "unlockedSystems" })
        Console.WriteLine(inspectionField + ": " + inspectionPlayer.GetValue(inspectionField, MongoDB.Bson.BsonNull.Value));
    var inspectionAvatars = inspectionDatabase.GetCollection<MongoDB.Bson.BsonDocument>("avatars");
    foreach (var avatar in inspectionAvatars.Find(new MongoDB.Bson.BsonDocument("owner", inspectionPlayer["roleId"])).ToList())
        Console.WriteLine("avatar: " + new MongoDB.Bson.BsonDocument
        {
            { "guid", avatar.GetValue("guid", MongoDB.Bson.BsonNull.Value) },
            { "templateId", avatar.GetValue("templateId", MongoDB.Bson.BsonNull.Value) },
            { "owner", avatar.GetValue("owner", MongoDB.Bson.BsonNull.Value) }
        });
    var inspectionScenes = inspectionPlayer.GetValue("scenes", new MongoDB.Bson.BsonArray()).AsBsonArray;
    foreach (var inspectionScene in inspectionScenes.Where(scene => scene["sceneNumId"].AsInt32 == 87))
        foreach (var inspectionScript in inspectionScene.AsBsonDocument.GetValue("scripts", new MongoDB.Bson.BsonArray()).AsBsonArray)
            if (inspectionScript["scriptId"].ToInt64() is 8700020000 or 8700000016)
                Console.WriteLine("opening_script: " + new MongoDB.Bson.BsonDocument
                {
                    { "scriptId", inspectionScript["scriptId"] },
                    { "state", inspectionScript["state"] },
                    { "stage", inspectionScript.AsBsonDocument.GetValue("stage", 0) }
                });
    return;
}
if (args.Length > 1 && args[1] == "--progression")
{
    try { await ProgressionChecks.Run(root); }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}
if (args.Length > 2 && args[1] == "--prepare-story-account")
{
    ProgressionChecks.PrepareStoryAccount(root, args[2]);
    return;
}
if (args.Length > 1 && args[1] == "--database")
{
    await DatabaseChecks.Run(root);
    return;
}
if (args.Length > 1 && args[1] == "--health")
{
    // Exercise the real HTTP handler without loading game resources or opening the game port.
    Campofinale.Server.config = new Campofinale.ConfigFile();
    var reservation = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    reservation.Start();
    int port = ((System.Net.IPEndPoint)reservation.LocalEndpoint).Port;
    reservation.Stop();
    using var web = new HttpServerLite.Webserver("127.0.0.1", port, false, null, null, Campofinale.Http.Dispatch.serverStatus);
    using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };
    web.Start();
    try
    {
        foreach (bool ready in new[] { false, true, false })
        {
            Campofinale.Server.Initialized = ready;
            using var result = await http.GetAsync($"http://127.0.0.1:{port}/serverStatus");
            using var body = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
            Require((int)result.StatusCode == (ready ? 200 : 503), $"health HTTP status matches readiness {ready}");
            Require(body.RootElement.GetProperty("status").GetString() == (ready ? "Online" : "Starting"), $"health body matches readiness {ready}");
        }
    }
    finally { web.Stop(); Campofinale.Server.Initialized = false; }
    return;
}
if (args.Length > 1 && args[1] == "--resources")
{
    Campofinale.ConfigFile config = Newtonsoft.Json.JsonConvert.DeserializeObject<Campofinale.ConfigFile>(File.ReadAllText(Path.Combine(root,"run/server_config.json")))!;
    Campofinale.Server.config = config;
    Campofinale.Resource.ResourceManager.Init(config);
    if (Campofinale.Resource.ResourceManager.missingResources) throw new InvalidDataException("Required resources are missing.");
    Console.WriteLine("PASS full ResourceManager initialization with current client resources");
    return;
}
void Require(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}
byte[] key = Enumerable.Range(0,32).Select(i => (byte)i).ToArray();
byte[] nonce = Convert.FromHexString("000000090000004A00000000");
byte[] vector = new byte[64];
using (var stream = new ChaChaStream(key, nonce)) stream.Transform(vector);
Require(Convert.ToHexString(vector).Equals("10F1E7E4D13B5915500FDD1FA32071C4C7D1F4C733C068030422AA9AC3D46C4ED2826446079FAA0914C2D705D98B02A2B5129CD1DE164EB9CBD083E8A2503C4E",StringComparison.Ordinal), "RFC 8439 block vector");
byte[] one = Enumerable.Range(0,511).Select(i=>(byte)i).ToArray();
byte[] many = (byte[])one.Clone();
using (var stream = new ChaChaStream(key,nonce)) stream.Transform(one);
using (var stream = new ChaChaStream(key,nonce))
{
    int offset = 0;
    foreach (int length in new[] {1,2,61,1,63,64,17,3,299})
    {
        stream.Transform(many.AsSpan(offset,length));
        offset += length;
    }
}
Require(one.SequenceEqual(many), "keystream persists across unaligned TCP reads");
Require(ClientTransport.BodyChecksum("123456789"u8) == 0xCBF43926, "CRC32 IEEE vector");
byte[] a = Packet.EncodePacket((int)ScMsgId.ScPing,new ScPing { ClientTs=123,ServerTs=456 });
Require(Packet.Read(a).DecodeBody<ScPing>().ClientTs == 123, "frame length and CRC verification accept valid packets");
byte[] tampered = (byte[])a.Clone();
tampered[^1] ^= 1;
bool checksumRejected = false;
try { Packet.Read(tampered); } catch (InvalidDataException) { checksumRejected = true; }
Require(checksumRejected, "corrupted frame body rejected");
bool oversizedRejected = false;
try { Packet.EncodePacket((int)ScMsgId.ScPing, new byte[65536]); } catch (InvalidDataException) { oversizedRejected = true; }
Require(oversizedRejected, "oversized frame cannot silently truncate its length prefix");
async Task VerifyPlayerFragments(int bodyLength, bool encrypted, bool batched, ulong acknowledgement = 0, bool sendByMessageId = false)
{
    // Reproduce the real 1.7.2 receiver's fixed-stride reassembly through Player.Send.
    // The former 65535-byte fragments passed a concatenating test client but left
    // holes when the game copied them at current_pack_index * 49152.
    const int clientFragmentSize = 0xC000;
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    using var receiver = new System.Net.Sockets.TcpClient();
    receiver.ReceiveTimeout = 5000;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    await receiver.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
    using var sender = await listener.AcceptSocketAsync();
    listener.Stop();
    var player = new Campofinale.Player(sender);
    using var receiveTransport = new ClientTransport();
    if (encrypted)
    {
        player.EnableEncryption(key, nonce);
        receiveTransport.Enable(key, nonce);
    }
    var original = new ScLogin { Uid = new string('x', bodyLength - 4) };
    if (original.CalculateSize() != bodyLength) throw new InvalidDataException("Unexpected fragmentation fixture size.");
    var message = new Packet().SetData(ScMsgId.ScLogin, original);
    Task sendTask = Task.Run(() =>
    {
        if (batched) player.BeginSendBatch();
        if (sendByMessageId) player.Send(ScMsgId.ScLogin, original, acknowledgement);
        else if (acknowledgement != 0) player.Send(message, acknowledgement);
        else player.Send(message);
        if (batched) player.EndSendBatch();
    });
    int fragmentCount = (bodyLength + clientFragmentSize - 1) / clientFragmentSize;
    byte[] reassembled = new byte[bodyLength];
    ulong? downSequence = null;
    for (int index = 0; index < fragmentCount; index++)
    {
        byte[] prefix = new byte[3];
        await receiver.GetStream().ReadExactlyAsync(prefix, timeout.Token);
        int fragmentLength = Packet.GetUInt16(prefix, 1);
        byte[] payload = new byte[prefix[0] + fragmentLength];
        await receiver.GetStream().ReadExactlyAsync(payload, timeout.Token);
        receiveTransport.DecryptPayload(payload);
        var frame = prefix.Concat(payload).ToArray();
        Packet fragment = Packet.Read(frame);
        var head = fragment.csHead;
        int expectedLength = Math.Min(clientFragmentSize, bodyLength - index * clientFragmentSize);
        if (fragmentLength != expectedLength || head.TotalPackCount != fragmentCount
            || head.CurrentPackIndex != index || head.Msgid != (int)ScMsgId.ScLogin)
            throw new InvalidDataException("Fragment does not follow the 1.7.2 receiver layout.");
        if (acknowledgement != 0 && head.UpSeqid != acknowledgement)
            throw new InvalidDataException("The explicit request acknowledgement changed during fragmentation.");
        downSequence ??= head.DownSeqid;
        if (head.DownSeqid != downSequence) throw new InvalidDataException("Fragment sequence changed during one message.");
        fragment.finishedBody.CopyTo(reassembled, index * clientFragmentSize);
    }
    await sendTask;
    Require(ScLogin.Parser.ParseFrom(reassembled).Uid == original.Uid,
        $"1.7.2 fixed-stride reassembly of {bodyLength} bytes (encrypted={encrypted}, batched={batched}, acknowledgement={acknowledgement}, messageIdOverload={sendByMessageId})");
    if (acknowledgement != 0)
    {
        // Incoming client frames can overwrite Packet.seqNext with a lower value.
        // That must not roll this player's next outgoing message backwards.
        Interlocked.Exchange(ref Packet.seqNext, 0);
        Task nextSend = Task.Run(() => player.Send(ScMsgId.ScPing, new ScPing { ClientTs = 456 }, acknowledgement));
        byte[] prefix = new byte[3];
        await receiver.GetStream().ReadExactlyAsync(prefix, timeout.Token);
        byte[] payload = new byte[prefix[0] + Packet.GetUInt16(prefix, 1)];
        await receiver.GetStream().ReadExactlyAsync(payload, timeout.Token);
        receiveTransport.DecryptPayload(payload);
        Packet nextMessage = Packet.Read(prefix.Concat(payload).ToArray());
        await nextSend;
        Require(nextMessage.csHead.DownSeqid > downSequence.GetValueOrDefault() && nextMessage.csHead.UpSeqid == acknowledgement,
            "outgoing sequence remains monotonic after the shared counter is reset");
    }
}
await VerifyPlayerFragments(49152, false, false);
await VerifyPlayerFragments(49153, false, true);
await VerifyPlayerFragments(403414, true, true);
await VerifyPlayerFragments(403414, false, true, acknowledgement: 123456789);
await VerifyPlayerFragments(403414, true, true, acknowledgement: 987654321, sendByMessageId: true);
async Task VerifyRequestAcknowledgements()
{
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    using var firstReceiver = new System.Net.Sockets.TcpClient();
    await firstReceiver.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
    using var firstSender = await listener.AcceptSocketAsync();
    using var secondReceiver = new System.Net.Sockets.TcpClient();
    await secondReceiver.ConnectAsync((System.Net.IPEndPoint)listener.LocalEndpoint);
    using var secondSender = await listener.AcceptSocketAsync();
    listener.Stop();
    var firstPlayer = new Campofinale.Player(firstSender);
    var secondPlayer = new Campofinale.Player(secondSender);
    var scope = typeof(Campofinale.Player).GetProperty("CurrentRequestSequence",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("Request sequence scope was not found.");
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    async Task<ulong> SendAndRead(Campofinale.Player player, System.Net.Sockets.TcpClient receiver, ulong explicitSequence = 0)
    {
        // A different session or outgoing message may have moved the legacy counter.
        Interlocked.Exchange(ref Packet.seqNext, 100000);
        player.Send(ScMsgId.ScPing, new ScPing { ClientTs = 123 }, explicitSequence);
        byte[] prefix = new byte[3];
        await receiver.GetStream().ReadExactlyAsync(prefix, timeout.Token);
        byte[] payload = new byte[prefix[0] + Packet.GetUInt16(prefix, 1)];
        await receiver.GetStream().ReadExactlyAsync(payload, timeout.Token);
        return Packet.Read(prefix.Concat(payload).ToArray()).csHead.UpSeqid;
    }
    scope.SetValue(firstPlayer, 100UL);
    scope.SetValue(secondPlayer, 7UL);
    Require(await SendAndRead(firstPlayer, firstReceiver) == 100UL, "outer request uses its own acknowledgement");
    scope.SetValue(firstPlayer, 91UL);
    Require(await SendAndRead(firstPlayer, firstReceiver) == 91UL, "first merged request uses its inner acknowledgement");
    Require(await SendAndRead(firstPlayer, firstReceiver, 777UL) == 777UL, "explicit acknowledgement overrides the request scope");
    ulong? childScope = await Task.Run(() =>
    {
        scope.SetValue(firstPlayer, 88UL);
        return (ulong?)scope.GetValue(firstPlayer);
    });
    Require(childScope == 88UL && (ulong?)scope.GetValue(firstPlayer) == 91UL,
        "request scope follows asynchronous work without changing its parent context");
    scope.SetValue(firstPlayer, 100UL);
    scope.SetValue(firstPlayer, 92UL);
    Require(await SendAndRead(firstPlayer, firstReceiver) == 92UL, "second merged request uses its inner acknowledgement");
    Require(await SendAndRead(secondPlayer, secondReceiver) == 7UL, "request acknowledgements are isolated between players");
    scope.SetValue(firstPlayer, 100UL);
    scope.SetValue(firstPlayer, null);
    Require(await SendAndRead(firstPlayer, firstReceiver) == 100UL, "push after scope exit uses the latest received sequence");
    scope.SetValue(secondPlayer, null);
    Require(await SendAndRead(secondPlayer, secondReceiver) == 7UL, "one player's latest acknowledgement does not affect another");
}
await VerifyRequestAcknowledgements();
var nullableStringProperty = new Campofinale.Resource.ResourceManager.LevelScene.LevelData.ParamKeyValue
{
    key = "current-client-null-string",
    value = new()
    {
        type = Campofinale.Resource.ParamRealType.StringList,
        valueArray = new[] { new Campofinale.Resource.ResourceManager.LevelScene.LevelData.ParamKeyValue.ParamValueAtom { valueString = null! } }
    }
};
Require(nullableStringProperty.ToProto().ValueStringList.Single() == "" && nullableStringProperty.ToScriptProperty().ValueStringList.Single() == "", "current resource null strings preserve list positions as protobuf defaults");
byte[] b = Packet.EncodePacket((int)ScMsgId.ScPing,new ScPing { ClientTs=789,ServerTs=1234 });
byte[] batch = a.Concat(b).ToArray();
byte[] clear = (byte[])batch.Clone();
using var transport = new ClientTransport();
transport.Enable(key,nonce);
transport.EncryptFrames(batch);
Require(batch.AsSpan(0,3).SequenceEqual(clear.AsSpan(0,3)) && batch.AsSpan(a.Length,3).SequenceEqual(clear.AsSpan(a.Length,3)), "all batched frame prefixes stay clear");
byte[] payload = batch.AsSpan(3,a.Length-3).ToArray().Concat(batch.AsSpan(a.Length+3).ToArray()).ToArray();
using (var reference = new ChaChaStream(key,nonce)) reference.Transform(payload);
Require(payload.SequenceEqual(a.AsSpan(3).ToArray().Concat(b.AsSpan(3).ToArray())), "encryption skips every frame prefix");
byte[] encryptedOne = batch.AsSpan(3,a.Length-3).ToArray();
transport.DecryptPayload(encryptedOne.AsSpan(0,1));
transport.DecryptPayload(encryptedOne.AsSpan(1));
Require(encryptedOne.SequenceEqual(a.AsSpan(3).ToArray()), "receive and send use independent cipher states");
byte[] invalid = {1,1,0,42};
bool rejected = false;
try { transport.EncryptFrames(invalid); } catch (InvalidDataException) { rejected = true; }
Require(rejected,"truncated batch rejected before state mutation");
byte[] currentLoginBytes = File.ReadAllBytes(Path.Combine(root,"triage/current-login.bin"));
CsLogin login = CsLogin.Parser.ParseFrom(currentLoginBytes);
Require(login.ClientVersion=="1.7.2" && login.Uid=="local-test" && login.Token=="local-token" && login.ClientPublicKey.Length>0, "current client login schema decodes in server");
byte[] publicKey = File.ReadAllBytes(Path.Combine(root,"exports/protocol/client-public-key.pem"));
byte[] wrapped = ClientTransport.EncryptSessionKey(publicKey,key);
ScLogin response = new() { Uid="local-test", ServerPublicKey=ByteString.CopyFrom(wrapped), ServerEncrypNonce=ByteString.CopyFrom(nonce) };
File.WriteAllBytes(Path.Combine(root,"triage/server-login-response.bin"),response.ToByteArray());
File.WriteAllText(Path.Combine(root,"triage/transport-reference.json"),JsonSerializer.Serialize(new {key=Convert.ToHexString(key),nonce=Convert.ToHexString(nonce),ciphertext=Convert.ToHexString(one),rsaCiphertext=Convert.ToBase64String(wrapped)}));
Console.WriteLine("PASS server handshake fixture exported for independent Python verification");
