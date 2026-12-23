using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Data;

/// <summary>
/// EnsureCreated var olan veritabanını güncellemez. Eski bir kelimeoyunu.db varsa
/// yeni sütunları burada ekliyoruz, böylece oyuncu ilerlemesi kaybolmuyor.
/// </summary>
public static class DbUpgrader
{
    private static async Task<HashSet<string>> ColumnsAsync(System.Data.Common.DbConnection conn, string table)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info('{table}');";
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) columns.Add(r.GetString(1));
        return columns;
    }

    public static async Task UpgradeAsync(GameDbContext db)
    {
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        var columns = await ColumnsAsync(conn, "LearnedWords");

        var adds = new List<string>();
        if (!columns.Contains("Box")) adds.Add("ALTER TABLE LearnedWords ADD COLUMN Box INTEGER NOT NULL DEFAULT 1;");
        if (!columns.Contains("HardCount")) adds.Add("ALTER TABLE LearnedWords ADD COLUMN HardCount INTEGER NOT NULL DEFAULT 0;");
        if (!columns.Contains("NextReview")) adds.Add("ALTER TABLE LearnedWords ADD COLUMN NextReview TEXT NOT NULL DEFAULT '2000-01-01 00:00:00';");

        foreach (var sql in adds) await db.Database.ExecuteSqlRawAsync(sql);

        // Yeni sütunlar EF sorgularından önce eklenmeli (sonraki adımlar Players/Words tablosunu EF ile okur)
        await UpgradeAdminAsync(db, conn);
        await UpgradeDailyAsync(db, conn);
        await UpgradePushAsync(db, conn);
        await UpgradeGuestsAndFeedbackAsync(db, conn);
        await UpgradeImprovementsAsync(db);
        await UpgradeFriendsAsync(db, conn);
        await UpgradePlayersAsync(db, conn);
        await UpgradeScoresAsync(db, conn);
        await UpgradeWordsAsync(db, conn);
        await UpgradeSessionsAsync(db);
        await UpgradeStatsAsync(db, conn);
    }

    /// <summary>KEL-54/58/59/60: oyuncu durumu, içe aktarma, denetim kaydı, ayarlar, yok sayılan denemeler.</summary>
    private static async Task UpgradeAdminAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var players = await ColumnsAsync(conn, "Players");
        if (!players.Contains("Status"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN \"Status\" TEXT NOT NULL DEFAULT 'active';");
        if (!players.Contains("HiddenFromLeaderboard"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN \"HiddenFromLeaderboard\" INTEGER NOT NULL DEFAULT 0;");
        var words = await ColumnsAsync(conn, "Words");
        if (!words.Contains("ImportBatchId"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Words ADD COLUMN \"ImportBatchId\" INTEGER NULL;");

        string[] sql =
        [
            """
            CREATE TABLE IF NOT EXISTS "ImportBatches" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ImportBatches" PRIMARY KEY AUTOINCREMENT,
                "At" TEXT NOT NULL,
                "FileName" TEXT NOT NULL,
                "Admin" TEXT NOT NULL,
                "Added" INTEGER NOT NULL,
                "Updated" INTEGER NOT NULL,
                "Skipped" INTEGER NOT NULL,
                "Errors" INTEGER NOT NULL,
                "Previous" TEXT NOT NULL,
                "RevertedAt" TEXT NULL
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS "AdminAudits" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AdminAudits" PRIMARY KEY AUTOINCREMENT,
                "At" TEXT NOT NULL,
                "Admin" TEXT NOT NULL,
                "Action" TEXT NOT NULL,
                "EntityType" TEXT NULL,
                "EntityId" TEXT NULL,
                "Before" TEXT NULL,
                "After" TEXT NULL,
                "Ip" TEXT NULL
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS "GameSettings" (
                "Key" TEXT NOT NULL CONSTRAINT "PK_GameSettings" PRIMARY KEY,
                "Value" TEXT NOT NULL,
                "UpdatedAt" TEXT NOT NULL
            );
            """,
            """
            CREATE TABLE IF NOT EXISTS "IgnoredGuesses" (
                "Text" TEXT NOT NULL CONSTRAINT "PK_IgnoredGuesses" PRIMARY KEY,
                "At" TEXT NOT NULL
            );
            """,
            """CREATE INDEX IF NOT EXISTS "IX_AdminAudits_At" ON "AdminAudits" ("At");""",
            """CREATE INDEX IF NOT EXISTS "IX_AdminAudits_EntityType_EntityId" ON "AdminAudits" ("EntityType", "EntityId");""",
            """CREATE INDEX IF NOT EXISTS "IX_Words_ImportBatchId" ON "Words" ("ImportBatchId");""",
        ];
        foreach (var s in sql) await db.Database.ExecuteSqlRawAsync(s);
    }

    /// <summary>KEL-78: misafir hesap işareti. KEL-75: geri bildirim tablosu (AUTOINCREMENT: MSJ kodu yeniden kullanılmaz).</summary>
    private static async Task UpgradeGuestsAndFeedbackAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var players = await ColumnsAsync(conn, "Players");
        if (!players.Contains("IsGuest"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN \"IsGuest\" INTEGER NOT NULL DEFAULT 0;");
        string[] sql =
        [
            """
            CREATE TABLE IF NOT EXISTS "Feedbacks" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Feedbacks" PRIMARY KEY AUTOINCREMENT,
                "PlayerId" INTEGER NOT NULL,
                "Text" TEXT NOT NULL,
                "AppVersion" TEXT NOT NULL,
                "LevelNo" INTEGER NOT NULL,
                "Screen" TEXT NULL,
                "Platform" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "ImprovementId" INTEGER NULL,
                CONSTRAINT "FK_Feedbacks_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """CREATE INDEX IF NOT EXISTS "IX_Feedbacks_PlayerId_CreatedAt" ON "Feedbacks" ("PlayerId", "CreatedAt");""",
            """CREATE INDEX IF NOT EXISTS "IX_Feedbacks_Status" ON "Feedbacks" ("Status");""",
        ];
        foreach (var s in sql) await db.Database.ExecuteSqlRawAsync(s);
    }

    /// <summary>KEL-139/140: arkadaş kodları, davet bilgisi ve Friendships tablosu.</summary>
    private static async Task UpgradeFriendsAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var players = await ColumnsAsync(conn, "Players");
        var adds = new List<string>();
        foreach (var (name, type) in new[] { ("FriendCode", "TEXT"), ("InviteCode", "TEXT"), ("InvitedById", "INTEGER"), ("InviteRewardAt", "TEXT") })
            if (!players.Contains(name)) adds.Add($"ALTER TABLE Players ADD COLUMN \"{name}\" {type} NULL;");
        foreach (var add in adds) await db.Database.ExecuteSqlRawAsync(add);
        string[] sql =
        [
            """
            CREATE TABLE IF NOT EXISTS "Friendships" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Friendships" PRIMARY KEY AUTOINCREMENT,
                "PlayerAId" INTEGER NOT NULL,
                "PlayerBId" INTEGER NOT NULL,
                "Status" TEXT NOT NULL,
                "ActorId" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_Friendships_Players_PlayerAId" FOREIGN KEY ("PlayerAId") REFERENCES "Players" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_Friendships_Players_PlayerBId" FOREIGN KEY ("PlayerBId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Friendships_PlayerAId_PlayerBId" ON "Friendships" ("PlayerAId", "PlayerBId");""",
            """CREATE INDEX IF NOT EXISTS "IX_Friendships_PlayerBId" ON "Friendships" ("PlayerBId");""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Players_FriendCode" ON "Players" ("FriendCode");""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Players_InviteCode" ON "Players" ("InviteCode");""",
            """CREATE INDEX IF NOT EXISTS "IX_Players_InvitedById" ON "Players" ("InvitedById");""",
            // Düello (KEL-141)
            """
            CREATE TABLE IF NOT EXISTS "Duels" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Duels" PRIMARY KEY AUTOINCREMENT,
                "Token" TEXT NOT NULL,
                "ChallengerId" INTEGER NOT NULL,
                "OpponentId" INTEGER NULL,
                "WordIds" TEXT NOT NULL,
                "Seed" INTEGER NOT NULL,
                "Status" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "ExpiresAt" TEXT NOT NULL,
                "DecidedAt" TEXT NULL,
                "WinnerId" INTEGER NULL,
                "RematchOfId" INTEGER NULL,
                CONSTRAINT "FK_Duels_Players_ChallengerId" FOREIGN KEY ("ChallengerId") REFERENCES "Players" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_Duels_Players_OpponentId" FOREIGN KEY ("OpponentId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Duels_Token" ON "Duels" ("Token");""",
            """CREATE INDEX IF NOT EXISTS "IX_Duels_ChallengerId" ON "Duels" ("ChallengerId");""",
            """CREATE INDEX IF NOT EXISTS "IX_Duels_OpponentId" ON "Duels" ("OpponentId");""",
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_Duels_RematchOfId" ON "Duels" ("RematchOfId");""",
            """CREATE INDEX IF NOT EXISTS "IX_Duels_Status_ExpiresAt" ON "Duels" ("Status", "ExpiresAt");""",
            """
            CREATE TABLE IF NOT EXISTS "DuelResults" (
                "DuelId" INTEGER NOT NULL,
                "PlayerId" INTEGER NOT NULL,
                "StartedAt" TEXT NOT NULL,
                "CompletedAt" TEXT NULL,
                "DurationMs" INTEGER NOT NULL,
                "Unaided" INTEGER NOT NULL,
                "ArticlesRight" INTEGER NOT NULL,
                "HintsUsed" INTEGER NOT NULL,
                "Words" TEXT NOT NULL,
                "Paid" INTEGER NOT NULL,
                "SeenAt" TEXT NULL,
                "Reaction" TEXT NULL,
                CONSTRAINT "PK_DuelResults" PRIMARY KEY ("DuelId", "PlayerId"),
                CONSTRAINT "FK_DuelResults_Duels_DuelId" FOREIGN KEY ("DuelId") REFERENCES "Duels" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_DuelResults_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """CREATE INDEX IF NOT EXISTS "IX_DuelResults_PlayerId_CompletedAt" ON "DuelResults" ("PlayerId", "CompletedAt");""",
        ];
        foreach (var s in sql) await db.Database.ExecuteSqlRawAsync(s);
    }

    /// <summary>KEL-92: iyileştirme önerileri tablosu.</summary>
    private static async Task UpgradeImprovementsAsync(GameDbContext db)
    {
        string[] sql =
        [
            """
            CREATE TABLE IF NOT EXISTS "Improvements" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Improvements" PRIMARY KEY AUTOINCREMENT,
                "Title" TEXT NOT NULL,
                "Rationale" TEXT NOT NULL,
                "Idea" TEXT NOT NULL,
                "Plan" TEXT NOT NULL,
                "Risks" TEXT NOT NULL,
                "Notes" TEXT NOT NULL,
                "Priority" TEXT NOT NULL,
                "Kind" TEXT NOT NULL,
                "Size" TEXT NOT NULL,
                "Timing" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "DeferUntil" TEXT NULL,
                "JiraKey" TEXT NULL,
                "ReleasedVersion" TEXT NULL,
                "ReleasedAt" TEXT NULL,
                "ApprovedHash" TEXT NULL,
                "ApprovedAt" TEXT NULL,
                "ApprovedBy" TEXT NULL,
                "CreatedBy" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "UpdatedAt" TEXT NOT NULL,
                "Rev" INTEGER NOT NULL);
            """,
            """CREATE INDEX IF NOT EXISTS "IX_Feedbacks_ImprovementId" ON "Feedbacks" ("ImprovementId");""",
        ];
        foreach (var s in sql) await db.Database.ExecuteSqlRawAsync(s);
    }

    /// <summary>KEL-143: düello bildirimleri. Var olan abonelikler sadece seri hatırlatması için açılmıştı.</summary>
    private static async Task UpgradePushAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var cols = await ColumnsAsync(conn, "PushSubscriptions");
        foreach (var (name, type) in new[]
        {
            ("Streak", "INTEGER NOT NULL DEFAULT 1"), ("Duels", "INTEGER NOT NULL DEFAULT 0"), ("DuelFrom", "TEXT NOT NULL DEFAULT '0001-01-01 00:00:00'"),
            ("DuelSentOn", "TEXT NULL"), ("DuelSentCount", "INTEGER NOT NULL DEFAULT 0"),
        })
            if (!cols.Contains(name))
#pragma warning disable EF1002   // sütun adı yukarıdaki sabit listeden
                await db.Database.ExecuteSqlRawAsync($"ALTER TABLE PushSubscriptions ADD COLUMN \"{name}\" {type};");
#pragma warning restore EF1002
    }

    /// <summary>KEL-17/18: günlük seri sütunları, DailyProgress ve ArticleQuizzes tabloları.</summary>
    private static async Task UpgradeDailyAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var players = await ColumnsAsync(conn, "Players");
        if (!players.Contains("StreakShields"))   // KEL-84
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN \"StreakShields\" INTEGER NOT NULL DEFAULT 0;");
        foreach (var col in new[] { "TileSkin", "Background", "Avatar" })
            if (!players.Contains(col))
#pragma warning disable EF1002   // sütun adı yukarıdaki sabit listeden
                await db.Database.ExecuteSqlRawAsync($"ALTER TABLE Players ADD COLUMN \"{col}\" TEXT NULL;");
#pragma warning restore EF1002
        if (!players.Contains("StreakDays"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN \"StreakDays\" INTEGER NOT NULL DEFAULT 0;");
        if (!players.Contains("BestStreak"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN \"BestStreak\" INTEGER NOT NULL DEFAULT 0;");
        if (!players.Contains("LastStreakDate"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN \"LastStreakDate\" TEXT NULL;");
        string[] sql =
        [
            """
            CREATE TABLE IF NOT EXISTS "DailyProgress" (
                "PlayerId" INTEGER NOT NULL,
                "Date" TEXT NOT NULL,
                "Levels" INTEGER NOT NULL,
                "Words" INTEGER NOT NULL,
                "RewardAt" TEXT NULL,
                "RewardCoins" INTEGER NOT NULL,
                CONSTRAINT "PK_DailyProgress" PRIMARY KEY ("PlayerId", "Date"),
                CONSTRAINT "FK_DailyProgress_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """
            CREATE TABLE IF NOT EXISTS "PushSubscriptions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PushSubscriptions" PRIMARY KEY AUTOINCREMENT,
                "PlayerId" INTEGER NOT NULL,
                "Endpoint" TEXT NOT NULL,
                "P256dh" TEXT NOT NULL,
                "Auth" TEXT NOT NULL,
                "Site" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "LastSentOn" TEXT NULL,
                CONSTRAINT "FK_PushSubscriptions_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_PushSubscriptions_Endpoint\" ON \"PushSubscriptions\" (\"Endpoint\");",
            "CREATE INDEX IF NOT EXISTS \"IX_PushSubscriptions_PlayerId\" ON \"PushSubscriptions\" (\"PlayerId\");",
            """
            CREATE TABLE IF NOT EXISTS "PlayerItems" (
                "PlayerId" INTEGER NOT NULL,
                "ItemId" TEXT NOT NULL,
                "Price" INTEGER NOT NULL,
                "At" TEXT NOT NULL,
                CONSTRAINT "PK_PlayerItems" PRIMARY KEY ("PlayerId", "ItemId"),
                CONSTRAINT "FK_PlayerItems_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """
            CREATE TABLE IF NOT EXISTS "DailyPuzzles" (
                "Date" TEXT NOT NULL CONSTRAINT "PK_DailyPuzzles" PRIMARY KEY,
                "WordIds" TEXT NOT NULL);
            """,
            """
            CREATE TABLE IF NOT EXISTS "DailyPuzzleResults" (
                "PlayerId" INTEGER NOT NULL,
                "Date" TEXT NOT NULL,
                "StartedAt" TEXT NOT NULL,
                "CompletedAt" TEXT NULL,
                "DurationMs" INTEGER NOT NULL,
                "Unaided" INTEGER NOT NULL,
                "HintsUsed" INTEGER NOT NULL,
                "SharedAt" TEXT NULL,
                CONSTRAINT "PK_DailyPuzzleResults" PRIMARY KEY ("PlayerId", "Date"),
                CONSTRAINT "FK_DailyPuzzleResults_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """CREATE INDEX IF NOT EXISTS "IX_DailyPuzzleResults_Date" ON "DailyPuzzleResults" ("Date");""",
            """
            CREATE TABLE IF NOT EXISTS "ArticleQuizzes" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_ArticleQuizzes" PRIMARY KEY,
                "PlayerId" INTEGER NOT NULL,
                "LevelNo" INTEGER NOT NULL,
                "WordIds" TEXT NOT NULL,
                "Answers" TEXT NOT NULL,
                "Correct" INTEGER NOT NULL,
                "CoinsEarned" INTEGER NOT NULL,
                "PointsEarned" INTEGER NOT NULL,
                "StartedAt" TEXT NOT NULL,
                "CompletedAt" TEXT NULL,
                CONSTRAINT "FK_ArticleQuizzes_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """CREATE UNIQUE INDEX IF NOT EXISTS "IX_ArticleQuizzes_PlayerId_LevelNo" ON "ArticleQuizzes" ("PlayerId", "LevelNo");""",
            """
            CREATE TABLE IF NOT EXISTS "ReviewRounds" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_ReviewRounds" PRIMARY KEY,
                "PlayerId" INTEGER NOT NULL,
                "Questions" TEXT NOT NULL,
                "Answered" INTEGER NOT NULL,
                "Correct" INTEGER NOT NULL,
                "CoinsEarned" INTEGER NOT NULL,
                "StartedAt" TEXT NOT NULL,
                "CompletedAt" TEXT NULL,
                CONSTRAINT "FK_ReviewRounds_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """,
            """CREATE INDEX IF NOT EXISTS "IX_ReviewRounds_PlayerId" ON "ReviewRounds" ("PlayerId");""",
        ];
        foreach (var s in sql) await db.Database.ExecuteSqlRawAsync(s);
        var daily = await ColumnsAsync(conn, "DailyProgress");   // KEL-85
        if (!daily.Contains("Repeats"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE DailyProgress ADD COLUMN \"Repeats\" INTEGER NOT NULL DEFAULT 0;");
        if (!daily.Contains("SilverAt"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE DailyProgress ADD COLUMN \"SilverAt\" TEXT NULL;");
        if (!daily.Contains("GoldAt"))
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE DailyProgress ADD COLUMN \"GoldAt\" TEXT NULL;");
    }

    /// <summary>KEL-56: oturum istatistik sütunları ve WordAttempts / WrongGuesses / DailyStats tabloları.</summary>
    private static async Task UpgradeStatsAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var cols = await ColumnsAsync(conn, "LevelSessions");
        var adds = new List<string>();
        void Col(string name, string def)
        {
            if (!cols.Contains(name)) adds.Add($"ALTER TABLE LevelSessions ADD COLUMN \"{name}\" {def};");
        }
        Col("Cefr", "TEXT NULL");
        Col("WordsTotal", "INTEGER NOT NULL DEFAULT 0");
        Col("WordsFound", "INTEGER NOT NULL DEFAULT 0");
        Col("DurationSec", "INTEGER NULL");
        Col("Stars", "INTEGER NULL");
        Col("Score", "INTEGER NULL");
        Col("ShufflesUsed", "INTEGER NOT NULL DEFAULT 0");
        Col("WrongTries", "INTEGER NOT NULL DEFAULT 0");
        Col("Platform", "TEXT NULL");
        Col("IsPwa", "INTEGER NOT NULL DEFAULT 0");
        Col("AppVersion", "TEXT NULL");
        Col("Kind", "TEXT NULL");   // KEL-82
        foreach (var sql in adds) await db.Database.ExecuteSqlRawAsync(sql);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "WordAttempts" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_WordAttempts" PRIMARY KEY AUTOINCREMENT,
                "SessionId" TEXT NOT NULL,
                "PlayerId" INTEGER NOT NULL,
                "WordId" INTEGER NOT NULL,
                "Found" INTEGER NOT NULL,
                "Hinted" INTEGER NOT NULL,
                "HintLetters" INTEGER NOT NULL,
                "SecondsToFind" INTEGER NULL,
                "WrongTriesBefore" INTEGER NOT NULL,
                CONSTRAINT "FK_WordAttempts_LevelSessions_SessionId" FOREIGN KEY ("SessionId") REFERENCES "LevelSessions" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "WrongGuesses" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_WrongGuesses" PRIMARY KEY AUTOINCREMENT,
                "SessionId" TEXT NOT NULL,
                "Text" TEXT NOT NULL,
                "At" TEXT NOT NULL,
                CONSTRAINT "FK_WrongGuesses_LevelSessions_SessionId" FOREIGN KEY ("SessionId") REFERENCES "LevelSessions" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "DailyStats" (
                "Date" TEXT NOT NULL CONSTRAINT "PK_DailyStats" PRIMARY KEY,
                "ActivePlayers" INTEGER NOT NULL,
                "NewPlayers" INTEGER NOT NULL,
                "Sessions" INTEGER NOT NULL,
                "CompletedSessions" INTEGER NOT NULL,
                "AbandonedSessions" INTEGER NOT NULL,
                "AvgDurationSec" REAL NOT NULL,
                "HintsUsed" INTEGER NOT NULL,
                "WordsFound" INTEGER NOT NULL,
                "UpdatedAt" TEXT NOT NULL
            );
            """);
        string[] indexes =
        [
            """CREATE INDEX IF NOT EXISTS "IX_LevelSessions_StartedAt" ON "LevelSessions" ("StartedAt");""",
            """CREATE INDEX IF NOT EXISTS "IX_WordAttempts_WordId" ON "WordAttempts" ("WordId");""",
            """CREATE INDEX IF NOT EXISTS "IX_WordAttempts_SessionId" ON "WordAttempts" ("SessionId");""",
            """CREATE INDEX IF NOT EXISTS "IX_WrongGuesses_SessionId" ON "WrongGuesses" ("SessionId");""",
        ];
        foreach (var ix in indexes) await db.Database.ExecuteSqlRawAsync(ix);
    }

    /// <summary>KEL-22: sunucunun verdiği bölüm oturumları.</summary>
    private static async Task UpgradeSessionsAsync(GameDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "LevelSessions" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_LevelSessions" PRIMARY KEY,
                "PlayerId" INTEGER NOT NULL,
                "LevelNo" INTEGER NOT NULL,
                "WordIds" TEXT NOT NULL,
                "StartedAt" TEXT NOT NULL,
                "CompletedAt" TEXT NULL,
                "HintsUsed" INTEGER NOT NULL DEFAULT 0,
                CONSTRAINT "FK_LevelSessions_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE INDEX IF NOT EXISTS \"IX_LevelSessions_PlayerId_StartedAt\" ON \"LevelSessions\" (\"PlayerId\", \"StartedAt\");");
    }

    /// <summary>KEL-52: Words tablosuna kaynak/pasif/çoğul/örnek/konu/tarih alanları ve
    /// Almanca + artikel üzerinde benzersiz index. Mevcut kelimeler Source = Seed olur.</summary>
    private static async Task UpgradeWordsAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var cols = await ColumnsAsync(conn, "Words");
        var adds = new List<string>();
        if (!cols.Contains("Source")) adds.Add("ALTER TABLE Words ADD COLUMN Source TEXT NOT NULL DEFAULT 'Seed';");
        if (!cols.Contains("IsActive")) adds.Add("ALTER TABLE Words ADD COLUMN IsActive INTEGER NOT NULL DEFAULT 1;");
        if (!cols.Contains("Plural")) adds.Add("ALTER TABLE Words ADD COLUMN Plural TEXT NULL;");
        if (!cols.Contains("Example")) adds.Add("ALTER TABLE Words ADD COLUMN Example TEXT NULL;");
        if (!cols.Contains("Topic")) adds.Add("ALTER TABLE Words ADD COLUMN Topic TEXT NULL;");
        if (!cols.Contains("CreatedAt")) adds.Add("ALTER TABLE Words ADD COLUMN CreatedAt TEXT NOT NULL DEFAULT '2026-12-19 00:00:00';");
        if (!cols.Contains("UpdatedAt")) adds.Add("ALTER TABLE Words ADD COLUMN UpdatedAt TEXT NULL;");
        if (!cols.Contains("UpdatedBy")) adds.Add("ALTER TABLE Words ADD COLUMN UpdatedBy TEXT NULL;");
        foreach (var sql in adds) await db.Database.ExecuteSqlRawAsync(sql);

        // Eski veritabanında IX_Words_German benzersizdi: "der See" ve "die See" birlikte olamıyordu.
        bool germanUnique = false;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA index_list('Words');";
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                if (r.GetString(1) == "IX_Words_German" && r.GetInt64(2) == 1) germanUnique = true;
        }
        if (germanUnique)
        {
            await db.Database.ExecuteSqlRawAsync("DROP INDEX \"IX_Words_German\";");
            await db.Database.ExecuteSqlRawAsync("CREATE INDEX \"IX_Words_German\" ON \"Words\" (\"German\");");
        }
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Words_IsActive\" ON \"Words\" (\"IsActive\");");
        await db.Database.ExecuteSqlRawAsync(
            "CREATE UNIQUE INDEX IF NOT EXISTS \"UX_Words_German_Article\" ON \"Words\" (\"German\" COLLATE NOCASE, IFNULL(\"Article\", '') COLLATE NOCASE);");
    }

    /// <summary>KEL-46: haftalık skor için puan kayıtları. Tablo yeni açılıyorsa eski bölüm sonuçlarından doldurulur.</summary>
    private static async Task UpgradeScoresAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ScoreEvents';";
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 0)
            {
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE "ScoreEvents" (
                        "Id" INTEGER NOT NULL CONSTRAINT "PK_ScoreEvents" PRIMARY KEY AUTOINCREMENT,
                        "PlayerId" INTEGER NOT NULL,
                        "Points" INTEGER NOT NULL,
                        "At" TEXT NOT NULL,
                        CONSTRAINT "FK_ScoreEvents_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
                    """);
                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO "ScoreEvents" ("PlayerId", "Points", "At")
                    SELECT "PlayerId", "BestScore", "PlayedAt" FROM "LevelResults" WHERE "BestScore" > 0;
                    """);
            }
        }
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_ScoreEvents_PlayerId\" ON \"ScoreEvents\" (\"PlayerId\");");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_ScoreEvents_At\" ON \"ScoreEvents\" (\"At\");");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Players_Score\" ON \"Players\" (\"Score\");");
    }

    /// <summary>KEL-40: güvenli giriş için oyuncu anahtarları, benzersiz isim anahtarı, kurtarma kodu.</summary>
    private static async Task UpgradePlayersAsync(GameDbContext db, System.Data.Common.DbConnection conn)
    {
        var cols = await ColumnsAsync(conn, "Players");
        if (!cols.Contains("NameKey")) await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN NameKey TEXT NOT NULL DEFAULT '';");
        if (!cols.Contains("RecoveryHash")) await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN RecoveryHash TEXT NULL;");
        if (!cols.Contains("LastPlayedAt")) await db.Database.ExecuteSqlRawAsync("ALTER TABLE Players ADD COLUMN LastPlayedAt TEXT NULL;");

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PlayerTokens" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PlayerTokens" PRIMARY KEY AUTOINCREMENT,
                "PlayerId" INTEGER NOT NULL,
                "TokenHash" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "LastUsedAt" TEXT NOT NULL,
                CONSTRAINT "FK_PlayerTokens_Players_PlayerId" FOREIGN KEY ("PlayerId") REFERENCES "Players" ("Id") ON DELETE CASCADE);
            """);
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_PlayerTokens_PlayerId\" ON \"PlayerTokens\" (\"PlayerId\");");
        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_PlayerTokens_TokenHash\" ON \"PlayerTokens\" (\"TokenHash\");");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Players_RecoveryHash\" ON \"Players\" (\"RecoveryHash\");");

        // Eski oyuncular: NameKey doldur; "Mehmet" ve "mehmet" gibi çakışanlara sayı ekle
        var players = await db.Players.OrderBy(p => p.Id).ToListAsync();
        var todo = players.Where(p => p.NameKey == "").ToList();
        // Dolu olanlar + bekleyenlerin orijinal adları: yeni ad hiçbiriyle çakışmasın
        var taken = players.Select(p => p.NameKey != "" ? p.NameKey : Services.Auth.NameKey(p.Name)).ToList();
        var used = players.Where(p => p.NameKey != "").Select(p => p.NameKey).ToHashSet();
        var changed = false;
        foreach (var p in todo)
        {
            var key = Services.Auth.NameKey(p.Name);
            if (used.Contains(key))   // aynı ismin ikinci kaydı → sonuna sayı ekle
            {
                var baseName = p.Name.Length > 17 ? p.Name[..17] : p.Name;
                var i = 2;
                string name;
                do name = $"{baseName}{i++}"; while (used.Contains(Services.Auth.NameKey(name)) || taken.Contains(Services.Auth.NameKey(name)));
                p.Name = name;
                key = Services.Auth.NameKey(name);
            }
            p.NameKey = key;
            used.Add(key);
            changed = true;
        }
        if (changed) await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Players_NameKey\" ON \"Players\" (\"NameKey\");");
    }
}
