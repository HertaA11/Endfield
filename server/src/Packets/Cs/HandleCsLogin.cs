using BeyondTools.VFS.Crypto;
using Campofinale.Database;
using Campofinale.Game;
using Campofinale.Game.Char;
using Campofinale.Network;
using Campofinale.Packets.Sc;
using Campofinale.Protocol;
using Campofinale.Resource;
using Google.Protobuf;
using System.Net;
using System.Security.Cryptography;
using static Campofinale.Resource.ResourceManager;

namespace Campofinale.Packets.Cs
{
    public class HandleCsLogin
    {
        private static readonly object LocalMockAccountLock = new();

        private static Account? ResolveLocalMockAccount(Player session, CsLogin request)
        {
            var options = Server.config.serverOptions;
            string configuredUid = options.localMockLoginUid;
            string uid = request.Uid;
            if (!options.clientMockLogin || options.useEncryption || string.IsNullOrEmpty(configuredUid)
                || (configuredUid != "*" && uid != configuredUid) || request.ClientVersion != GameConstants.GAME_VERSION
                || uid.Length == 0 || uid.Length > 20 || !uid.All(c => c >= '0' && c <= '9')
                || !ulong.TryParse(uid, out ulong numericUid) || numericUid == 0
                || session.socket.RemoteEndPoint is not IPEndPoint endpoint || !IPAddress.IsLoopback(endpoint.Address))
            {
                return null;
            }

            // Keep the mock identity separate from accounts created by the SDK.
            string username = "local_mock_" + uid;
            lock (LocalMockAccountLock)
            {
                Account account = DatabaseManager.db.GetAccountByUid(uid);
                if (account == null)
                {
                    DatabaseManager.db.CreateAccount(username, uid);
                    account = DatabaseManager.db.GetAccountByUid(uid);
                }
                return account?.username == username ? account : null;
            }
        }

        [Server.Handler(CsMsgId.CsSetGender)]
        public static void HandleCsSetGender(Player session, CsMsgId cmdId, Packet packet)
        {
            CsSetGender req = packet.DecodeBody<CsSetGender>();
            if (session.chars.Count < 2)
            {
                if (req.Gender == Gender.GenMale)
                {
                    session.AddCharacter("chr_0002_endminm", true);
                    session.RemoveCharacter("chr_0003_endminf");
                }
                else
                {
                    session.AddCharacter("chr_0003_endminf", true);
                    session.RemoveCharacter("chr_0002_endminm");
                }

                session.teamIndex = 0;
                session.teams[0].leader = session.chars[0].guid;
                session.teams[0].members = new() { session.chars[0].guid };
                ScCharBagSetTeam setTeam = new()
                {
                    CharTeam = { session.teams[0].members },
                    LeaderId = session.teams[0].leader,
                    ScopeName = 1,
                    TeamIndex = 0,
                    TeamType = CharBagTeamType.Main,
                };

                session.Send(ScMsgId.ScCharBagSetTeam, setTeam);
                session.Send(new PacketScCharBagSetCurrTeamIndex(session));

                session.Send(new PacketScSelfSceneInfo(session, SelfInfoReasonType.SlrChangeTeam));
            }

            ScSetGender rsp = new()
            {
                Gender = req.Gender,
            };
            session.gender = rsp.Gender;

            session.Send(ScMsgId.ScSetGender, rsp);

        }
        [Server.Handler(CsMsgId.CsLogin)]
        public static void Handle(Player session, CsMsgId cmdId, Packet packet)
        {
            CsLogin req = packet.DecodeBody<CsLogin>();
            if (Server.clients.Count > Server.config.serverOptions.maxPlayers)
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode()
                {
                    Details = "{\"message\":\"Server full\"}",
                    ErrorCode = (int)CODE.ErrCommonServerOverload,
                });
                session.Disconnect();
                return;
            }
            Account? account = DatabaseManager.db.GetAccountByTokenGrant(req.Token)
                ?? ResolveLocalMockAccount(session, req);
            if (account == null)
            {
                bool numericUid = req.Uid.Length > 0 && req.Uid.Length <= 20 && req.Uid.All(c => c >= '0' && c <= '9');
                StardustUtils.Logger.Print($"Login rejected: uid={(numericUid ? req.Uid : "<non-numeric>")}, version={req.ClientVersion}, localMock={Server.config.serverOptions.clientMockLogin}, encryption={Server.config.serverOptions.useEncryption}");
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode()
                {
                    Details = "{\"message\":\"Local account authorization required\"}",
                    ErrorCode = (int)CODE.ErrLoginProcessLogin,
                });
                session.Disconnect();
                return;
            }
            ScLogin rsp = new()
            {

                Uid = req.Uid,
                LoginToken = req.Token,
                //IsFirstLogin = false,
                //IsReconnect = false,
                LastRecvUpSeqid = packet.csHead.UpSeqid,
                //ServerPublicKey=ByteString.FromBase64("MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAsRv5n/xNvqfdq27626nt\r\n+GUaSAxM2Wj2lKB6jGhj4+PxNjoXqYXL6AHBYrjg8w7PTiQTMWlPrIvqjqo6oK4Qlwv2Vr8/tU35PkxHjm0+LTCwssfBS9vW5TnMeMkITKrUV01dipcIacr0Y8f9SoimrMi+3GAM/VJldQFFs51a9RbHA3L4bJCshNAfWCT3noXa74sKZJGvPO2L0WvAXjvc+hv39UR3VVAhWFPmWzpcHOJpCk+7f3xl3PHJ2IwRi3QaF5ML9DK3DOv660Pkluyps8n430n4xG8hQqSAegWDWNVV8huGZzdJfcnrGuMMk843p8WiaxLDhhXbNk0eUdd5swIDAQAB")
                ServerTimeZone = 2,
                ServerTime = DateTime.UtcNow.ToUnixTimestampMilliseconds(),

            };
            byte[] encKey = GenerateRandomBytes(32);
            byte[] serverEncrypNonce = GenerateRandomBytes(12);
            if (Server.config.serverOptions.useEncryption)
            {
                rsp.ServerPublicKey = ByteString.CopyFrom(ClientTransport.EncryptSessionKey(req.ClientPublicKey.Span, encKey));
                rsp.ServerEncrypNonce = ByteString.CopyFrom(serverEncrypNonce);
            }
            if (req.ClientVersion == GameConstants.GAME_VERSION || req.ClientVersion == GameConstants.GAME_VERSION_ANDROID)
            {
                if (account == null)
                {
                    session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode()
                    {
                        Details = "{\"message\":\"Account error\"}",
                        ErrorCode = (int)CODE.ErrLoginProcessLogin,
                    });
                    session.Disconnect();
                    return;
                }
                bool exist = session.Load(account.id);

                rsp.Uid = "" + session.accountId;
                if (!exist || (session.IsStoryMode && !session.roleCreationCompleted))
                {
                     rsp.IsFirstLogin = true;
                    //session.gender = Gender.GenInvalid;

                    //session.Send(ScMsgId.ScLogin, rsp);
                    //session.Send(new PacketScSyncBaseData(session));
                    //return;
                }
                session.Send(ScMsgId.ScLogin, rsp,packet.csHead.UpSeqid);
                if (Server.config.serverOptions.useEncryption)
                    session.EnableEncryption(encKey, serverEncrypNonce);

            }
            else
            {
                session.Send(ScMsgId.ScNtfErrorCode, new ScNtfErrorCode()
                {
                    Details = "{\"message\":\"Unsupported client version\"}",
                    ErrorCode = (int)CODE.ErrCommonClientVersionNotEqual
                });
                session.Disconnect();
                return;
            }

            session.BeginSendBatch();
            try
            {
            session.Send(new PacketScSyncBaseData(session));
            
            session.Send(ScMsgId.ScSceneClientIdInfo, new ScSceneClientIdInfo()
            {
                RoleIdx = 6,
                LastMaxIdx = session.random.v
            });
            session.Send(new PacketScItemBagScopeSync(session, ItemValuableDepotType.Weapon));
            session.Send(new PacketScItemBagScopeSync(session, ItemValuableDepotType.WeaponGem));
            session.Send(new PacketScItemBagScopeSync(session, ItemValuableDepotType.Equip));
            session.Send(new PacketScItemBagScopeSync(session, ItemValuableDepotType.CommercialItem));
            session.Send(new PacketScItemBagScopeSync(session, ItemValuableDepotType.Factory));
            session.Send(new PacketScItemBagScopeSync(session, ItemValuableDepotType.SpecialItem));
            session.Send(new PacketScSyncAllMail(session));
            session.Send(new PacketScSceneCollectionSync(session));
            session.Send(new PacketScSyncAllMission(session));
            session.Send(ScMsgId.ScSyncAllGuide, session.missionSystem.BuildGuideSync());
            session.Send(new PacketScGachaSync(session));
            ScSettlementSyncAll settlements = new ScSettlementSyncAll()
            {
                LastTickTime = DateTime.UtcNow.ToUnixTimestampMilliseconds(),

            };
            var characterTableList = characterTable.Values.ToList();
            int stid = 3;
            foreach (var item in settlementBasicDataTable)
            {
                settlements.Settlements.Add(new Settlement()
                {
                    Level = 1,
                    SettlementId = item.Value.settlementId,
                    RemainMoney = 1000,
                    Exp = 1,
                   
                    UnlockTs = DateTime.UtcNow.AddHours(1).ToUnixTimestampMilliseconds(),
                   

                    OfficerCharTemplateId = characterTableList[stid].charId,


                });
                stid++;
            }

            session.Send(ScMsgId.ScSettlementSyncAll, settlements);
            session.Send(new PacketScSyncAllRoleScene(session));
            session.Send(new PacketScGameMechanicsSync(session));

            session.Send(new PacketScSyncWallet(session));
            session.Send(new PacketScSyncAllGameVar(session));
            session.Send(new PacketScSyncAllUnlock(session));
            session.Send(new PacketScSyncAllBitset(session));
            session.Send(new PacketScSyncAllMiniGame(session));

            session.Send(new PacketScShopSync(session));
            session.Send(new PacketScAchieveSync(session));
            session.Send(new PacketScSceneMapMarkSync(session));
            session.Send(new PacketScAdventureBookSync(session));
            session.Send(new PacketScAdventureSyncAll(session));
            session.Send(new PacketScFactorySync(session));
            session.Send(new PacketScFactorySyncScope(session));
            session.Send(new PacketScFactorySyncChapter(session, "domain_1"));
            session.Send(new PacketScFactorySyncChapter(session, "domain_2"));
            session.Send(new PacketScSyncCharBagInfo(session));
            session.Send(new PacketScSyncAllDialog(session));
            session.Send(new PacketScSpaceshipSync(session));
            session.Send(new PacketScSyncFullDungeonStatus(session));
            session.Send(new PacketScActivitySync(session));
            session.Send(new PacketScDomainDevelopmentSystemSync(session));
            session.Send(ScMsgId.ScSyncAllWiki, new ScSyncAllWiki()
            {

            });
            session.Send(ScMsgId.ScPaySyncCashShops, new ScPaySyncCashShops() { ShopMgr = new() });
            session.Send(new PacketScSnsGetChatList(session));
            session.Send(ScMsgId.ScSyncFullDataEnd, new ScSyncFullDataEnd());
            session.Send(new PacketScFriendListSimpleSync(session));
            session.Send(new PacketScBpSyncAll(session));
            //session.Send(new PacketScFriendListQuery(session));
            session.Send(new PacketScFriendPersonalDataSync(session));
            session.EnterScene();
            session.Initialized = true;
            session.Update();
            session.adventureBookManager.data.dailyLogin++;
            session.adventureBookManager.TaskUpdate(ConditionType.CheckStatisticVal, null);
                }
                finally
                {
                    session.EndSendBatch();
                }


        }
        static byte[] GenerateRandomBytes(int length)
        {
            byte[] bytes = new byte[length];
            RandomNumberGenerator.Fill(bytes);
            return bytes;
        }
        static byte[] ConvertPemToBytes(string pem)
        {
            string base64Key = pem
                .Replace("-----BEGIN PUBLIC KEY-----", "")
                .Replace("-----END PUBLIC KEY-----", "")
                .Replace("\n", "")
                .Replace("\r", "");
            return Convert.FromBase64String(base64Key);
        }

        // Crittografare con RSA (PKCS#1)
        static byte[] EncryptWithRsa(byte[] data, byte[] publicKeyBytes)
        {
            var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(publicKeyBytes, out _);
            return rsa.Encrypt(data, RSAEncryptionPadding.Pkcs1);
        }

    }
}
