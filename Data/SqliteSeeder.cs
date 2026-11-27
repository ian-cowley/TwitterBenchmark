using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TwitterBenchmark.Data;

public static class SqliteSeeder
{
    public static int Seed(int postCount = 500_000, string dbFilePath = "twitter_bench.db")
    {
        if (postCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(postCount), "Post count must be positive.");

        int userCount = Math.Min(50_000, Math.Max(10, postCount));
        int likeCount = postCount * 4;

        string fullPath = Path.GetFullPath(dbFilePath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(fullPath))
            File.Delete(fullPath);

        Console.WriteLine($"[*] Seeding SQLite database at: {fullPath} ({userCount:N0} users, {postCount:N0} posts, {likeCount:N0} likes)");
        var sw = System.Diagnostics.Stopwatch.StartNew();

        using var conn = new SqliteConnection($"Data Source={fullPath};Pooling=False;");
        conn.Open();

        ExecutePragma(conn, "PRAGMA journal_mode = WAL;");
        ExecutePragma(conn, "PRAGMA synchronous = OFF;");
        ExecutePragma(conn, "PRAGMA cache_size = -128000;");
        ExecutePragma(conn, "PRAGMA temp_store = MEMORY;");

        using (var ddl = conn.CreateCommand())
        {
            ddl.CommandText = """
                CREATE TABLE users (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    username TEXT NOT NULL UNIQUE,
                    created_at TEXT NOT NULL DEFAULT (datetime('now'))
                );
                CREATE TABLE posts (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    user_id INTEGER NOT NULL REFERENCES users(id),
                    content TEXT NOT NULL,
                    created_at TEXT NOT NULL DEFAULT (datetime('now'))
                );
                CREATE TABLE likes (
                    user_id INTEGER NOT NULL REFERENCES users(id),
                    post_id INTEGER NOT NULL REFERENCES posts(id),
                    created_at TEXT NOT NULL DEFAULT (datetime('now')),
                    PRIMARY KEY (user_id, post_id)
                );
                """;
            ddl.ExecuteNonQuery();
        }

        // 1. Seed users
        using (var tx = conn.BeginTransaction())
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO users (username, created_at) VALUES ($u, $ts);";
            var pUser = cmd.CreateParameter(); pUser.ParameterName = "$u"; cmd.Parameters.Add(pUser);
            var pTs = cmd.CreateParameter(); pTs.ParameterName = "$ts"; cmd.Parameters.Add(pTs);
            cmd.Prepare();

            for (int i = 1; i <= userCount; i++)
            {
                pUser.Value = $"user_{i}";
                pTs.Value = string.Create(CultureInfo.InvariantCulture, $"2026-09-01 12:00:{i % 60:00}");
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        // 2. Seed posts in chunks
        const int batchSize = 50_000;
        for (int start = 1; start <= postCount; start += batchSize)
        {
            int end = Math.Min(postCount, start + batchSize - 1);
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO posts (user_id, content, created_at) VALUES ($uid, $content, $ts);";
            var pUid = cmd.CreateParameter(); pUid.ParameterName = "$uid"; cmd.Parameters.Add(pUid);
            var pContent = cmd.CreateParameter(); pContent.ParameterName = "$content"; cmd.Parameters.Add(pContent);
            var pTs = cmd.CreateParameter(); pTs.ParameterName = "$ts"; cmd.Parameters.Add(pTs);
            cmd.Prepare();

            for (int i = start; i <= end; i++)
            {
                pUid.Value = ((i % userCount) + 1);
                pContent.Value = $"Post #{i}: Real-world benchmark post simulating Twitter/X feed activity.";
                pTs.Value = string.Create(CultureInfo.InvariantCulture, $"2026-09-15 10:{(i / 60) % 60:00}:{i % 60:00}");
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        // 3. Seed likes in chunks
        const int likeBatch = 100_000;
        for (int start = 1; start <= likeCount; start += likeBatch)
        {
            int end = Math.Min(likeCount, start + likeBatch - 1);
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO likes (user_id, post_id, created_at) VALUES ($uid, $pid, $ts);";
            var pUid = cmd.CreateParameter(); pUid.ParameterName = "$uid"; cmd.Parameters.Add(pUid);
            var pPid = cmd.CreateParameter(); pPid.ParameterName = "$pid"; cmd.Parameters.Add(pPid);
            var pTs = cmd.CreateParameter(); pTs.ParameterName = "$ts"; cmd.Parameters.Add(pTs);
            cmd.Prepare();

            for (int i = start; i <= end; i++)
            {
                pUid.Value = ((i % userCount) + 1);
                pPid.Value = (((long)i * 17) % postCount + 1);
                pTs.Value = string.Create(CultureInfo.InvariantCulture, $"2026-09-20 14:{(i / 60) % 60:00}:{i % 60:00}");
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        using (var idxCmd = conn.CreateCommand())
        {
            idxCmd.CommandText = """
                CREATE INDEX idx_posts_created_at_desc ON posts (created_at DESC);
                CREATE INDEX idx_posts_user_id ON posts (user_id);
                CREATE INDEX idx_likes_post_id ON likes (post_id);
                """;
            idxCmd.ExecuteNonQuery();
        }

        ExecutePragma(conn, "PRAGMA synchronous = NORMAL;");
        conn.Close();
        sw.Stop();
        Console.WriteLine($"[OK] Seeded {fullPath} in {sw.Elapsed.TotalSeconds:F2}s.");
        return 0;
    }

    private static void ExecutePragma(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
