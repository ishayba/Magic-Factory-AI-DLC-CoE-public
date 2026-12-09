// Unified Portal AI-DLC · AidlcSync
using System.Text.Json;
using System.Text.Json.Nodes;
using AidlcSync.Model;
using AidlcSync.Parsing;
using AidlcSync.Storage;
using Xunit;

namespace AidlcSync.Tests;

public class GoldenTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
    private static readonly long AsOf = AidlcParser.ParseTime("2026-10-16T12:00:00Z")!.Value;

    /// <summary>מפרק את fixtures/repos כמו שהשרת מפרק ריפו אמיתי.</summary>
    public static List<IntentRecord> ParseFixtures()
    {
        var org = new OrgMap(Path.Combine(Fixtures, "org-map.json"));
        var reposDir = Path.Combine(Fixtures, "repos");
        var result = new List<IntentRecord>();
        foreach (var repoDir in Directory.GetDirectories(reposDir))
        {
            var repo = Path.GetFileName(repoDir);
            var files = Directory.GetFiles(repoDir, "*.md", SearchOption.AllDirectories)
                .Select(f => (Path.GetRelativePath(repoDir, f).Replace('\\', '/'), File.ReadAllText(f)));
            foreach (var g in AidlcPaths.Group(files))
            {
                var id = $"{repo}/{g.Space}/{g.Label}";
                result.Add(AidlcParser.BuildIntent(id, repo, g.Space, g.Label, g.StateMd!, g.Audits.Select(a => a.Text), AsOf, org.Find(id, g.Label, repo)));
            }
        }
        return result.OrderBy(i => i.Id, StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void Parser_matches_golden_output()
    {
        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures, "expected", "portal-data.json")))!["intents"]!.AsArray()
            .OrderBy(n => n!["id"]!.GetValue<string>(), StringComparer.Ordinal).ToList();
        var actual = JsonSerializer.SerializeToNode(ParseFixtures(), JsonIntentStore.Json)!.AsArray().ToList();

        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            var diff = JsonDiff.Find(expected[i], actual[i], expected[i]!["id"]!.GetValue<string>());
            Assert.True(diff is null, diff);
        }
    }

    [Fact]
    public void Title_from_label_follows_portal_rules()
    {
        Assert.Equal("Core-API", AidlcParser.TitleFromLabel("260906-core-api"));
        Assert.Equal("HR-Portal", AidlcParser.TitleFromLabel("261004-hr-portal"));
    }
}

/// <summary>השוואת JSON עם הודעה שמראה איפה ההבדל. מספרים מושווים לפי ערך.</summary>
public static class JsonDiff
{
    public static string? Find(JsonNode? a, JsonNode? b, string path)
    {
        if (a is null || b is null) return a is null && b is null ? null : $"{path}: {a?.ToJsonString() ?? "null"} ≠ {b?.ToJsonString() ?? "null"}";
        switch (a)
        {
            case JsonObject oa when b is JsonObject ob:
                foreach (var key in oa.Select(kv => kv.Key).Union(ob.Select(kv => kv.Key)))
                {
                    var d = Find(oa[key], ob[key], $"{path}.{key}");
                    if (d is not null) return d;
                }
                return null;
            case JsonArray xa when b is JsonArray xb:
                if (xa.Count != xb.Count) return $"{path}: אורך {xa.Count} ≠ {xb.Count}";
                for (var i = 0; i < xa.Count; i++) { var d = Find(xa[i], xb[i], $"{path}[{i}]"); if (d is not null) return d; }
                return null;
            case JsonValue va when b is JsonValue vb:
                if (va.TryGetValue<decimal>(out var na) && vb.TryGetValue<decimal>(out var nb)) return na == nb ? null : $"{path}: {na} ≠ {nb}";
                return va.ToJsonString() == vb.ToJsonString() ? null : $"{path}: {va.ToJsonString()} ≠ {vb.ToJsonString()}";
            default:
                return $"{path}: סוג שונה";
        }
    }
}

public class JsonStoreTests
{
    [Fact]
    public async Task Save_is_idempotent_and_removes_deleted_intents()
    {
        var path = Path.Combine(Path.GetTempPath(), $"aidlc-{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonIntentStore(path);
            var all = GoldenTests.ParseFixtures().Where(i => i.Repo == "core-systems").ToList();
            var snap = new RepoSnapshot("P/core-systems", "core-systems", "abc", "2026-10-16T12:00:00Z", Array.Empty<RawFile>(), all.Select(i => i.Id).ToList());

            await store.SaveRepoAsync(snap, all);
            await store.SaveRepoAsync(snap, all);
            Assert.Equal(all.Count, (await new JsonIntentStore(path).GetPortalDataAsync()).Intents.Count);

            var fewer = all.Take(1).ToList();
            await store.SaveRepoAsync(snap with { IntentIds = fewer.Select(i => i.Id).ToList() }, fewer);
            var reread = await new JsonIntentStore(path).GetPortalDataAsync();
            Assert.Single(reread.Intents);
            Assert.Equal(fewer[0].Id, reread.Intents[0].Id);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
