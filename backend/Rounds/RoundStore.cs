using Microsoft.Azure.Cosmos;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace backend.Rounds;

/// <summary>En spelares rundor i rådata från Min Golf, som de sparas i Cosmos DB.</summary>
public class GolferDoc
{
    /// <summary>Spelarens golf-id (YYMMDD-NNN).</summary>
    [JsonProperty("id")] public string Id { get; set; } = "";
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public DateTime Modified { get; set; }
    /// <summary>När rundorna senast hämtades från Min Golf. Saknas i äldre dokument: använd då Modified.</summary>
    public DateTime? LastSynced { get; set; }
    public string Gender { get; set; } = "";
    [JsonProperty("scores")] public JArray Scores { get; set; } = new();
}

/// <summary>Läser och sparar spelarnas rundor i Cosmos DB, ett dokument per spelare.</summary>
public class RoundStore(CosmosClient client)
{
    private const string Database = "GolferServiceDB";
    private const string ContainerName = "Golfers_v2";

    private readonly Container _container = client.GetContainer(Database, ContainerName);

    public static async Task EnsureCreatedAsync(CosmosClient client)
    {
        var db = await client.CreateDatabaseIfNotExistsAsync(Database);
        await db.Database.CreateContainerIfNotExistsAsync(ContainerName, "/id");
    }

    public async Task<GolferDoc?> GetAsync(string id)
    {
        try
        {
            return (await _container.ReadItemAsync<GolferDoc>(id, new PartitionKey(id))).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task SaveAsync(GolferDoc doc) => _container.UpsertItemAsync(doc, new PartitionKey(doc.Id));

    /// <summary>
    /// Dokumentet för ett golf-id. Finns det bara under det gamla id:t (saltad hash)
    /// flyttas det till golf-id:t först.
    /// </summary>
    public async Task<GolferDoc?> GetOrMoveAsync(string golfId, string? legacyId)
    {
        var doc = await GetAsync(golfId);
        if (doc is not null || legacyId is null) return doc;
        if (await GetAsync(legacyId) is not { } legacy) return null;

        legacy.Id = golfId;
        await SaveAsync(legacy);
        await _container.DeleteItemAsync<GolferDoc>(legacyId, new PartitionKey(legacyId));
        return legacy;
    }

    /// <summary>Slår ihop sparade och nyhämtade rundor. Har de samma id vinner den nyhämtade.</summary>
    public static JArray Merge(JArray stored, IEnumerable<JObject> fetched)
    {
        var merged = new JArray();
        var ids = new HashSet<string>();
        foreach (var s in fetched)
        {
            merged.Add(s);
            if ((string?)s["id"] is { } id) ids.Add(id);
        }
        foreach (var s in stored.OfType<JObject>())
            if ((string?)s["id"] is not { } id || !ids.Contains(id))
                merged.Add(s);
        return merged;
    }

    /// <summary>Datum för den senaste sparade rundan, så att bara nyare behöver hämtas.</summary>
    public static DateTime? Newest(JArray scores) =>
        scores.OfType<JObject>().Select(s => s["date"]?.Type == JTokenType.Date ? (DateTime?)s["date"] : null).Max();
}
