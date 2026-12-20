using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Campofinale;
using Campofinale.Database;
using Campofinale.Game;
using Campofinale.Game.Char;
using Campofinale.Network;
using Campofinale.Packets.Cs;
using Campofinale.Protocol;
using Campofinale.Resource;
using Google.Protobuf;
using Newtonsoft.Json;

internal static class TeamChecks
{
    public static async Task Run()
    {
        Server.config = new ConfigFile();
        Server.config.logOptions.packets = false;
        Server.config.serverOptions.useEncryption = false;
        using var fixtureSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var player = CreateFixture(fixtureSocket);
        var ownedBefore = JsonConvert.SerializeObject(player.chars);
        player.teams[0] = new Team { name = "Keep team name", leader = 999, members = new() { 999, 30, 20, 30, 10 } };
        player.teams[1] = new Team { leader = 999 };
        Require(player.NormalizeTeams(), "legacy stale and duplicate team references are repaired");
        Require(player.teams[0].members.SequenceEqual(new ulong[] { 30, 20, 10 })
            && player.teams[0].leader == 30 && player.teams[0].name == "Keep team name",
            "repair preserves valid member order and replaces only the invalid leader");
        Require(player.teams[1].members.Count == 0 && player.teams[1].leader == 0,
            "noncurrent empty teams remain empty with no dangling leader");
        Require(JsonConvert.SerializeObject(player.chars) == ownedBefore,
            "repair preserves existing character GUIDs and character progression");
        var repaired = SnapshotTeams(player);
        Require(!player.NormalizeTeams() && SnapshotTeams(player) == repaired,
            "repeating team repair is idempotent");

        player.teams[0].leader = 20;
        Require(!player.NormalizeTeams() && player.teams[0].leader == 20,
            "an existing valid leader and member order remain unchanged");
        foreach (var (gender, expected) in new[] { (Gender.GenFemale, 20UL), (Gender.GenMale, 10UL) })
        {
            player.gender = gender;
            player.teams[0] = new Team { leader = 999, members = new() { 999 } };
            Require(player.NormalizeTeams() && player.teams[0].members.SequenceEqual(new[] { expected })
                && player.teams[0].leader == expected && player.gender == gender,
                $"an empty current team uses the owned administrator for saved gender {gender}");
        }
        player.gender = Gender.GenFemale;
        player.chars.RemoveAll(character => character.guid == 20);
        player.RebuildCharacterIndex();
        player.teamIndex = -1;
        player.teams[0].members = null!;
        Require(player.NormalizeTeams() && player.teamIndex == 0 && player.teams[0].leader == 10
            && player.chars.Count == 4 && player.gender == Gender.GenFemale,
            "missing preferred administrator falls back to an owned character without creating or changing one");
        player.chars.Add(new Character { guid = 60, id = "test_character_6", level = 22 });
        player.RebuildCharacterIndex();
        player.teams[0] = new Team { leader = 10, members = new() { 10, 30, 40, 50, 60 } };
        Require(player.NormalizeTeams() && player.teams[0].members.SequenceEqual(new ulong[] { 10, 30, 40, 50 }),
            "legacy oversized teams retain only their first four valid members");

        var buildSnapshot = typeof(Player).GetMethod("BuildPlayerData", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Player snapshot method is missing.");
        var saved = (PlayerData)buildSnapshot.Invoke(player, null)!;
        var savedMembers = saved.teams[0].members.ToArray();
        player.teams[0].members.Clear();
        player.teams[0].leader = 0;
        Require(saved.teams[0].members.SequenceEqual(savedMembers) && saved.teams[0].leader == 10,
            "queued player snapshots own their team objects and member lists");

        await VerifyInvalidRequests();
        Console.WriteLine("PASS team repair and invalid-request regressions without MongoDB or game resources");
    }

    private static Player CreateFixture(Socket socket)
    {
        var player = new Player(socket) { gender = Gender.GenFemale, teamIndex = 0 };
        player.chars = new()
        {
            new Character { guid = 10, id = "chr_0002_endminm", level = 17, xp = 43, curHp = 321 },
            new Character { guid = 20, id = "chr_0003_endminf", level = 18, xp = 44, curHp = 322 },
            new Character { guid = 30, id = "test_character_3", level = 19 },
            new Character { guid = 40, id = "test_character_4", level = 20 },
            new Character { guid = 50, id = "test_character_5", level = 21 }
        };
        player.RebuildCharacterIndex();
        player.teams = Enumerable.Range(0, 5).Select(_ => new Team()).ToList();
        player.teams[0] = new Team { leader = 10, members = new() { 10, 20 } };
        return player;
    }

    private static async Task VerifyInvalidRequests()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var receiver = new TcpClient();
        await receiver.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        using var sender = await listener.AcceptSocketAsync();
        listener.Stop();
        var player = CreateFixture(sender);
        ulong sequence = 300;

        async Task Reject(string description, CsMsgId command, IMessage request, Action<Player, CsMsgId, Packet> handler)
        {
            var before = SnapshotTeams(player);
            var requestSequence = ++sequence;
            handler(player, command, new Packet
            {
                csHead = new CSHead { UpSeqid = requestSequence, Msgid = (int)command },
                cmdId = (int)command,
                finishedBody = request.ToByteArray()
            });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var prefix = new byte[3];
            await receiver.GetStream().ReadExactlyAsync(prefix, timeout.Token);
            var payload = new byte[prefix[0] + Packet.GetUInt16(prefix, 1)];
            await receiver.GetStream().ReadExactlyAsync(payload, timeout.Token);
            var response = Packet.Read(prefix.Concat(payload).ToArray());
            Require(response.csHead.Msgid == (int)ScMsgId.ScNtfErrorCode
                && response.DecodeBody<ScNtfErrorCode>().ErrorCode == (int)CODE.ErrCommonParamInvalid
                && response.csHead.UpSeqid == requestSequence && SnapshotTeams(player) == before,
                description + " is rejected with its request sequence and leaves teams unchanged");
        }

        foreach (var request in new[]
        {
            new CsCharBagSetTeam { TeamIndex = -1, LeaderId = 10, CharTeam = { 10 } },
            new CsCharBagSetTeam { TeamIndex = 5, LeaderId = 10, CharTeam = { 10 } },
            new CsCharBagSetTeam { TeamIndex = 0, LeaderId = 999, CharTeam = { 999 } },
            new CsCharBagSetTeam { TeamIndex = 0, LeaderId = 10, CharTeam = { 10, 10 } },
            new CsCharBagSetTeam { TeamIndex = 0, LeaderId = 10, CharTeam = { 10, 20, 30, 40, 50 } },
            new CsCharBagSetTeam { TeamIndex = 0, LeaderId = 30, CharTeam = { 10, 20 } },
            new CsCharBagSetTeam { TeamIndex = 0, LeaderId = 0 }
        })
            await Reject("invalid SetTeam", CsMsgId.CsCharBagSetTeam, request, HandleCsCharBagSetTeam.Handle);
        foreach (var request in new[]
        {
            new CsCharBagSetCurrTeamIndex { TeamIndex = -1, LeaderId = 10 },
            new CsCharBagSetCurrTeamIndex { TeamIndex = 1, LeaderId = 10 },
            new CsCharBagSetCurrTeamIndex { TeamIndex = 0, LeaderId = 999 }
        })
            await Reject("invalid SetCurrTeamIndex", CsMsgId.CsCharBagSetCurrTeamIndex, request, HandleCsCharBagSetCurrTeamIndex.Handle);
        foreach (var request in new[]
        {
            new CsCharBagSetTeamLeader { TeamIndex = -1, Leaderid = 10, TeamType = CharBagTeamType.Main },
            new CsCharBagSetTeamLeader { TeamIndex = 0, Leaderid = 999, TeamType = CharBagTeamType.Main },
            new CsCharBagSetTeamLeader { TeamIndex = 0, Leaderid = 30, TeamType = CharBagTeamType.Main },
            new CsCharBagSetTeamLeader { TeamIndex = 0, Leaderid = 10, TeamType = (CharBagTeamType)999 }
        })
            await Reject("invalid SetTeamLeader", CsMsgId.CsCharBagSetTeamLeader, request, HandleCsCharBagSetTeamLeader.Handle);
    }

    private static string SnapshotTeams(Player player) => JsonConvert.SerializeObject(new { player.teamIndex, player.teams });

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }
}
