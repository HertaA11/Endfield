using System.Text.Json;
using System.Runtime.CompilerServices;
using Campofinale.Game.Factory;
using Campofinale.Game.Spaceship;
using MongoDB.Bson;
using MongoDB.Driver;
using AdventureBookData = Campofinale.Game.Adventure.AdventureBookManager.AdventureBookData;
using BattlePassPlayerData = Campofinale.Game.BP.BattlePassManager.BattlePassPlayerData;
using GameDatabase = Campofinale.Database.Database;
using FactoryData = Campofinale.Game.Factory.FactoryManager.FactoryData;

internal static class DatabaseChecks
{
    public static async Task Run(string root)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "run", "server_config.json")));
        string uri = config.RootElement.GetProperty("mongoDatabase").GetProperty("uri").GetString()
            ?? throw new InvalidDataException("The configured MongoDB URI is missing.");
        string databaseName = "Campofinale_172_verification_" + Guid.NewGuid().ToString("N");
        Console.WriteLine("Verification database: " + databaseName);

        var settings = MongoClientSettings.FromConnectionString(uri);
        settings.ServerSelectionTimeout = TimeSpan.FromSeconds(5);
        var stored = new MongoClient(settings).GetDatabase(databaseName);
        await stored.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1));
        var database = new GameDatabase(uri, databaseName);

        await CheckAdventureSnapshots(database, stored);
        await CheckBattlePassSnapshots(database, stored);
        await CheckSpaceshipCharSnapshots(database, stored);
        await CheckSpaceshipRoomSnapshots(database, stored);
        await CheckFactorySnapshots(database, stored);
        Console.WriteLine("PASS MongoDB snapshot persistence; verification database retained: " + databaseName);
    }

    private static async Task CheckAdventureSnapshots(GameDatabase database, IMongoDatabase stored)
    {
        const ulong roleId = 739001;
        var collection = stored.GetCollection<BsonDocument>("adventureBookData");
        var filter = new BsonDocument("roleId", (long)roleId);
        var first = new AdventureBookData { roleId = roleId, dailyLogin = 1, adventureBookStage = 2 };
        await database.UpsertAdventureBookDataAsync(first);
        ObjectId originalId = first._id;
        var saved = await collection.Find(filter).SingleAsync();
        Require(originalId != ObjectId.Empty && saved["_id"].AsObjectId == originalId && saved["dailyLogin"].AsInt32 == 1,
            "adventure async first save assigns and returns its stored identity");
        await collection.UpdateOneAsync(filter, Builders<BsonDocument>.Update.Set("legacyExtra", "keep-adventure"));

        var next = new AdventureBookData
        {
            roleId = roleId,
            dailyLogin = 2,
            adventureBookStage = 3,
            claimedStageRewards = new HashSet<int> { 2, 7 }
        };
        await database.UpsertAdventureBookDataAsync(next);
        saved = await collection.Find(filter).SingleAsync();
        Require(next._id == originalId && saved["_id"].AsObjectId == originalId
                && saved["dailyLogin"].AsInt32 == 2 && saved["adventureBookStage"].AsInt32 == 3
                && saved["claimedStageRewards"].AsBsonArray.Select(value => value.AsInt32).ToHashSet().SetEquals(new[] { 2, 7 }),
            "adventure fresh empty-ID snapshot updates the same record and its reward state");

        var wrongId = new AdventureBookData
        {
            _id = ObjectId.GenerateNewId(),
            roleId = roleId,
            dailyLogin = 3,
            dailyActivation = 27,
            claimedStageRewards = new HashSet<int> { 2, 7, 8 }
        };
        database.UpsertAdventureBookData(wrongId);
        saved = await collection.Find(filter).SingleAsync();
        Require(wrongId._id == originalId && saved["_id"].AsObjectId == originalId
                && saved["dailyLogin"].AsInt32 == 3 && saved["dailyActivation"].AsInt32 == 27,
            "adventure synchronous save preserves the stored identity when a snapshot carries another ID");

        var final = new AdventureBookData { roleId = roleId, dailyLogin = 4, dailyCheckinDay = 9, lastCheckinTime = 172172172 };
        await database.UpsertAdventureBookDataAsync(final);
        saved = await collection.Find(filter).SingleAsync();
        Require(final._id == originalId && saved["dailyLogin"].AsInt32 == 4 && saved["dailyCheckinDay"].AsInt32 == 9
                && saved["lastCheckinTime"].AsInt64 == 172172172 && saved["legacyExtra"].AsString == "keep-adventure"
                && await collection.CountDocumentsAsync(filter) == 1,
            "adventure alternating saves keep one record, the latest state, and unknown legacy fields");

        var separate = new AdventureBookData { roleId = roleId + 1, dailyLogin = 10 };
        database.UpsertAdventureBookData(separate);
        Require(separate._id != ObjectId.Empty && separate._id != originalId
                && await collection.CountDocumentsAsync(Builders<BsonDocument>.Filter.Empty) == 2,
            "adventure synchronous insertion keeps a different player independent");
    }

    private static async Task CheckBattlePassSnapshots(GameDatabase database, IMongoDatabase stored)
    {
        const ulong roleId = 739001;
        const string season = "verification-season-a";
        var collection = stored.GetCollection<BsonDocument>("battlePassData");
        var filter = new BsonDocument { { "roleId", (long)roleId }, { "seasonId", season } };
        var first = new BattlePassPlayerData { roleId = roleId, seasonId = season, exp = 5, level = 2 };
        database.UpsertBPPlayerData(first);
        ObjectId originalId = first._id;
        var saved = await collection.Find(filter).SingleAsync();
        Require(originalId != ObjectId.Empty && saved["_id"].AsObjectId == originalId && saved["exp"].AsInt32 == 5,
            "battle pass synchronous first save assigns and returns its stored identity");
        await collection.UpdateOneAsync(filter, Builders<BsonDocument>.Update.Set("legacyExtra", "keep-battle-pass"));

        var next = new BattlePassPlayerData
        {
            roleId = roleId,
            seasonId = season,
            exp = 15,
            level = 3,
            claimedRewards = new Dictionary<string, HashSet<int>> { { "free", new HashSet<int> { 1, 3 } } }
        };
        await database.UpsertBPPlayerDataAsync(next);
        saved = await collection.Find(filter).SingleAsync();
        Require(next._id == originalId && saved["_id"].AsObjectId == originalId && saved["exp"].AsInt32 == 15
                && saved["claimedRewards"]["free"].AsBsonArray.Select(value => value.AsInt32).ToHashSet().SetEquals(new[] { 1, 3 }),
            "battle pass fresh empty-ID snapshot updates the same season and claimed rewards");

        var wrongId = new BattlePassPlayerData
        {
            _id = ObjectId.GenerateNewId(),
            roleId = roleId,
            seasonId = season,
            exp = 25,
            level = 4,
            ownPremiumTier = true
        };
        database.UpsertBPPlayerData(wrongId);
        saved = await collection.Find(filter).SingleAsync();
        Require(wrongId._id == originalId && saved["_id"].AsObjectId == originalId && saved["exp"].AsInt32 == 25
                && saved["level"].AsInt32 == 4 && saved["ownPremiumTier"].AsBoolean,
            "battle pass synchronous save preserves the stored identity when a snapshot carries another ID");

        var final = new BattlePassPlayerData { roleId = roleId, seasonId = season, exp = 35, level = 5, ownOriginiumTier = true };
        await database.UpsertBPPlayerDataAsync(final);
        saved = await collection.Find(filter).SingleAsync();
        Require(final._id == originalId && saved["exp"].AsInt32 == 35 && saved["level"].AsInt32 == 5
                && saved["ownOriginiumTier"].AsBoolean && saved["legacyExtra"].AsString == "keep-battle-pass"
                && await collection.CountDocumentsAsync(filter) == 1,
            "battle pass alternating saves keep one record, the latest state, and unknown legacy fields");

        var otherSeason = new BattlePassPlayerData { roleId = roleId, seasonId = "verification-season-b", exp = 45 };
        await database.UpsertBPPlayerDataAsync(otherSeason);
        var allSeasons = await collection.Find(new BsonDocument("roleId", (long)roleId)).ToListAsync();
        Require(otherSeason._id != ObjectId.Empty && otherSeason._id != originalId && allSeasons.Count == 2
                && allSeasons.Single(value => value["seasonId"].AsString == season)["exp"].AsInt32 == 35
                && allSeasons.Single(value => value["seasonId"].AsString == "verification-season-b")["exp"].AsInt32 == 45,
            "battle pass asynchronous insertion keeps different seasons independent for the same player");
    }

    private static async Task CheckSpaceshipCharSnapshots(GameDatabase database, IMongoDatabase stored)
    {
        const ulong owner = 739101;
        const string charId = "verification-char-a";
        var filter = new BsonDocument { { "owner", (long)owner }, { "id", charId } };
        ObjectId originalId = await CheckSnapshotUpdates(
            stored, "spaceship_chars", "spaceship character", filter,
            (id, revision) => new SpaceshipChar { _id = id, owner = owner, id = charId, favorability = revision },
            snapshot => snapshot._id,
            database.UpsertSpaceshipChar, database.UpsertSpaceshipCharAsync,
            (saved, revision) => saved["favorability"].AsInt32 == revision);

        var otherOwner = new SpaceshipChar { owner = owner + 1, id = charId, favorability = 71 };
        var otherChar = new SpaceshipChar { owner = owner, id = "verification-char-b", favorability = 72 };
        database.UpsertSpaceshipChar(otherOwner);
        await database.UpsertSpaceshipCharAsync(otherChar);
        var all = await stored.GetCollection<BsonDocument>("spaceship_chars").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Require(all.Count == 3 && otherOwner._id != ObjectId.Empty && otherChar._id != ObjectId.Empty
                && new[] { originalId, otherOwner._id, otherChar._id }.Distinct().Count() == 3
                && all.Single(value => value["_id"].AsObjectId == originalId)["favorability"].AsInt32 == 4
                && all.Single(value => value["owner"].ToInt64() == (long)owner + 1)["favorability"].AsInt32 == 71
                && all.Single(value => value["id"].AsString == "verification-char-b")["favorability"].AsInt32 == 72,
            "spaceship character business key isolates both different owners and different character IDs");
    }

    private static async Task CheckSpaceshipRoomSnapshots(GameDatabase database, IMongoDatabase stored)
    {
        const ulong owner = 739201;
        const string roomId = "verification-room-a";
        var filter = new BsonDocument { { "owner", (long)owner }, { "id", roomId } };
        ObjectId originalId = await CheckSnapshotUpdates(
            stored, "spaceship_rooms", "spaceship room", filter,
            (id, revision) => new SpaceshipRoom
            {
                _id = id, owner = owner, id = roomId, level = revision,
                stationedCharList = new() { "verification-stationed-" + revision }
            },
            snapshot => snapshot._id,
            database.UpsertSpaceshipRoom, database.UpsertSpaceshipRoomAsync,
            (saved, revision) => saved["level"].AsInt32 == revision
                && saved["stationedCharList"].AsBsonArray.Single().AsString == "verification-stationed-" + revision);

        var otherOwner = new SpaceshipRoom { owner = owner + 1, id = roomId, level = 71 };
        var otherRoom = new SpaceshipRoom { owner = owner, id = "verification-room-b", level = 72 };
        database.UpsertSpaceshipRoom(otherOwner);
        await database.UpsertSpaceshipRoomAsync(otherRoom);
        var all = await stored.GetCollection<BsonDocument>("spaceship_rooms").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Require(all.Count == 3 && otherOwner._id != ObjectId.Empty && otherRoom._id != ObjectId.Empty
                && new[] { originalId, otherOwner._id, otherRoom._id }.Distinct().Count() == 3
                && all.Single(value => value["_id"].AsObjectId == originalId)["level"].AsInt32 == 4
                && all.Single(value => value["owner"].ToInt64() == (long)owner + 1)["level"].AsInt32 == 71
                && all.Single(value => value["id"].AsString == "verification-room-b")["level"].AsInt32 == 72,
            "spaceship room business key isolates both different owners and different room IDs");
    }

    private static async Task CheckFactorySnapshots(GameDatabase database, IMongoDatabase stored)
    {
        const ulong roleId = 739301;
        var filter = new BsonDocument("roleId", (long)roleId);
        ObjectId originalId = await CheckSnapshotUpdates(
            stored, "factory", "factory", filter,
            (id, revision) => FactorySnapshot(roleId, id, revision),
            snapshot => snapshot._id,
            database.UpsertFactoryData, database.UpsertFactoryDataAsync,
            (saved, revision) => saved["chapters"].AsBsonArray.Single()["domainDevelopmentLevel"].AsInt32 == revision);

        var separate = FactorySnapshot(roleId + 1, ObjectId.Empty, 71);
        await database.UpsertFactoryDataAsync(separate);
        var all = await stored.GetCollection<BsonDocument>("factory").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Require(all.Count == 2 && separate._id != ObjectId.Empty && separate._id != originalId
                && all.Single(value => value["roleId"].ToInt64() == (long)roleId)["chapters"].AsBsonArray.Single()["domainDevelopmentLevel"].AsInt32 == 4
                && all.Single(value => value["roleId"].ToInt64() == (long)roleId + 1)["chapters"].AsBsonArray.Single()["domainDevelopmentLevel"].AsInt32 == 71,
            "factory business key keeps different players and their chapter progress independent");
    }

    private static FactoryData FactorySnapshot(ulong roleId, ObjectId id, int revision)
    {
        // FactoryChapter's gameplay constructor needs an online player and
        // resources. This DB fixture supplies only its persisted data instead.
        var chapter = (FactoryChapter)RuntimeHelpers.GetUninitializedObject(typeof(FactoryChapter));
        chapter.chapterId = "verification-domain";
        chapter.ownerId = roleId;
        chapter.domainDevelopmentLevel = revision;
        chapter.nodes = new();
        chapter.blackboard = new();
        chapter.regionsLevels = new();
        chapter.quickbars = new();
        chapter.panelStorePurchasedGoods = new();
        return new FactoryData { roleId = roleId, _id = id, chapters = new() { chapter } };
    }

    private static async Task<ObjectId> CheckSnapshotUpdates<T>(
        IMongoDatabase stored, string collectionName, string label, BsonDocument filter,
        Func<ObjectId, int, T> create, Func<T, ObjectId> identity,
        Action<T> save, Func<T, Task> saveAsync, Func<BsonDocument, int, bool> stateMatches)
    {
        var collection = stored.GetCollection<BsonDocument>(collectionName);
        var first = create(ObjectId.Empty, 0);
        save(first);
        ObjectId originalId = identity(first);
        var saved = await collection.Find(filter).SingleAsync();
        Require(originalId != ObjectId.Empty && saved["_id"].AsObjectId == originalId && stateMatches(saved, 0),
            label + " synchronous insertion assigns and returns the stored identity");
        await collection.UpdateOneAsync(filter, Builders<BsonDocument>.Update.Set("legacyExtra", "keep-" + collectionName));

        for (int revision = 1; revision <= 4; revision++)
        {
            // Exercise empty and incorrect IDs through each public save entry.
            ObjectId snapshotId = revision is 2 or 3 ? ObjectId.GenerateNewId() : ObjectId.Empty;
            var snapshot = create(snapshotId, revision);
            bool useAsync = revision % 2 == 1;
            if (useAsync) await saveAsync(snapshot);
            else save(snapshot);
            saved = await collection.Find(filter).SingleAsync();
            Require(identity(snapshot) == originalId && saved["_id"].AsObjectId == originalId
                    && stateMatches(saved, revision) && saved["legacyExtra"].AsString == "keep-" + collectionName
                    && await collection.CountDocumentsAsync(filter) == 1,
                $"{label} {(useAsync ? "async" : "sync")} {(snapshotId == ObjectId.Empty ? "empty" : "incorrect")}-ID snapshot updates one record, preserves its identity and unknown fields (revision {revision})");
        }
        return originalId;
    }

    private static void Require(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
