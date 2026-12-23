using System.Text.Json;
using System.Text.Json.Serialization;

namespace DxfSorter.Web.Services;

/// <summary>Vestluse ja postkasti päringud NAS-i (api.php share_*, 1.16.0). Vead tulevad AuthException-ina serveri tekstiga.</summary>
public static class ChatApi
{
    /// <summary>Üks üleslaaditav osa (api.php MAX_PART on 2 MB).</summary>
    public const int PartSize = 1024 * 1024;
    /// <summary>Ühe faili piir (api.php MAX_SHARE_FILE).</summary>
    public const long MaxFile = 100L * 1024 * 1024;
    /// <summary>Kuni 10 faili ühes sõnumis (api.php MAX_DRAWING_FILES).</summary>
    public const int MaxFiles = 10;
    public static readonly string[] Reactions = { "👍", "❤️", "😂", "😮", "😢", "🙏", "✅" };

    public sealed class Person
    {
        public string email { get; set; } = "";
        public string name { get; set; } = "";
        public bool admin { get; set; }
        /// <summary>1.17.0: konto all töötajate nimed (sõnumi saab adresseerida ühele neist).</summary>
        public List<string> operators { get; set; } = new();
        public string Shown => string.IsNullOrWhiteSpace(name) ? email : name;
    }

    public sealed class Topic
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public string parent { get; set; } = "";
        public bool closed { get; set; }
    }

    public sealed class Party
    {
        public string email { get; set; } = "";
        public string name { get; set; } = "";
        [JsonPropertyName("operator")] public string Operator { get; set; } = "";
    }

    public sealed class Attach
    {
        public int n { get; set; }
        public string name { get; set; } = "";
        public long size { get; set; }
    }

    public sealed class Reaction
    {
        public string emoji { get; set; } = "";
        public string name { get; set; } = "";
        public bool mine { get; set; }
    }

    /// <summary>Painutuse seadistuse lühiinfo kaardile.</summary>
    public sealed class Bend
    {
        public string summary { get; set; } = "";
        public string verdict { get; set; } = "";
        public string reason { get; set; } = "";
        public string tools { get; set; } = "";
    }

    public sealed class Message
    {
        public string id { get; set; } = "";
        public string thread { get; set; } = "";
        public string reply_to { get; set; } = "";
        public string topic { get; set; } = "";
        public long time { get; set; }
        public Party from { get; set; } = new();
        public Party to { get; set; } = new();
        public string title { get; set; } = "";
        public string question { get; set; } = "";
        public bool suggestion { get; set; }
        public string version { get; set; } = "";
        public string computer { get; set; } = "";
        public List<Attach> files { get; set; } = new();
        public string state { get; set; } = "";
        public string state_by { get; set; } = "";
        public bool done { get; set; }
        public string done_note { get; set; } = "";
        public List<string> group_members { get; set; } = new();
        public string kind { get; set; } = "";
        public string marked_file { get; set; } = "";
        public int marked_page { get; set; }
        public bool plain { get; set; }
        public Bend bend { get; set; }
        public bool mine { get; set; }
        [JsonConverter(typeof(ArrayOrEmpty<Reaction>))]
        public List<Reaction> reactions { get; set; } = new();
        public List<string> seen { get; set; } = new();
        public bool read { get; set; }
        public bool archived { get; set; }
    }

    /// <summary>Tagasi vanemale versioonile viidud NAS annab uuema serveri salvestatud reaktsioonid objektina: siis tühi loend,
    /// et kogu postkast ei jääks laadimata.</summary>
    public sealed class ArrayOrEmpty<T> : JsonConverter<List<T>>
    {
        public override List<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.StartArray) return JsonSerializer.Deserialize<List<T>>(ref reader, options);
            reader.Skip();
            return new();
        }

        public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
    }

    public sealed class Latest
    {
        public string id { get; set; } = "";
        public string title { get; set; } = "";
        public string from { get; set; } = "";
        public long time { get; set; }
    }

    public sealed class Typing
    {
        public string key { get; set; } = "";
        public string name { get; set; } = "";
    }

    public sealed class Flags
    {
        public bool pinned { get; set; }
        public bool muted { get; set; }
    }

    public sealed class Prefs
    {
        public Dictionary<string, Flags> conversations { get; set; } = new();
        public List<string> stars { get; set; } = new();
    }

    public sealed class Live
    {
        public string stamp { get; set; } = "";
        /// <summary>Loetuks märkimiste ja eelistuste tempel.</summary>
        public string reads { get; set; } = "";
        public List<string> online { get; set; } = new();
        public List<Typing> typing { get; set; } = new();
    }

    private static List<T> Items<T>(JsonElement reply, string name) =>
        reply.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.Deserialize<List<T>>() ?? new() : new();

    public static async Task<List<Person>> PeopleAsync() => Items<Person>(await Auth.GetAsync("people"), "people");

    /// <summary>Kanalid ja serveri vestluse versioon (2 = reaktsioonid, „kirjutab“, kohalolek ja eelistused).</summary>
    public static async Task<(List<Topic> Topics, int Chat)> TopicsAsync()
    {
        var reply = await Auth.GetAsync("share_topics");
        var chat = reply.TryGetProperty("chat", out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 1;
        return (Items<Topic>(reply, "topics"), chat);
    }

    public static async Task<List<Message>> ListAsync() => Items<Message>(await Auth.GetAsync("share_list&channels=1&limit=1000"), "messages");

    public static async Task<(int Unread, Latest Latest)> UnreadAsync()
    {
        var reply = await Auth.GetAsync("share_unread&channels=1");
        var unread = reply.TryGetProperty("unread", out var count) && count.ValueKind == JsonValueKind.Number ? count.GetInt32() : 0;
        var latest = reply.TryGetProperty("latest", out var value) && value.ValueKind == JsonValueKind.Object ? value.Deserialize<Latest>() : null;
        return (unread, latest);
    }

    /// <summary>Üks sõnum koos Painutuse seadistusega (job). Märgib sõnumi loetuks.</summary>
    public static async Task<(Message Message, JsonElement? Job)> GetAsync(string id)
    {
        var reply = await Auth.GetAsync("share_get&id=" + Uri.EscapeDataString(id));
        var message = reply.GetProperty("message");
        JsonElement? job = message.TryGetProperty("job", out var value) && value.ValueKind == JsonValueKind.Object ? value.Clone() : null;
        return (message.Deserialize<Message>() ?? new(), job);
    }

    public static async Task SendAsync(object body) => await Auth.PostAsync("share_send", body);

    public static async Task DeleteAsync(string id) => await Auth.PostAsync("share_delete", new { id });

    public static async Task ArchiveAsync(string id, bool archived) => await Auth.PostAsync("share_archive", new { id, archived });

    public static async Task StateAsync(string id, string state, string operatorName) =>
        await Auth.PostAsync("share_state", new { id, state, @operator = operatorName ?? "" });

    public static async Task<Live> LiveAsync() => (await Auth.GetAsync("share_live")).Deserialize<Live>() ?? new();

    public static async Task TypingAsync(object body) => await Auth.PostAsync("share_typing", body);

    public static async Task MarkReadAsync(IEnumerable<string> ids) => await Auth.PostAsync("share_read", new { ids = ids.ToList() });

    public static async Task<Message> ReactAsync(string id, string emoji) =>
        (await Auth.PostAsync("share_react", new { id, emoji })).GetProperty("message").Deserialize<Message>();

    public static async Task<Prefs> PrefsAsync() => ReadPrefs(await Auth.GetAsync("share_prefs"));

    public static async Task<Prefs> SavePinnedAsync(string key, bool pinned) => ReadPrefs(await Auth.PostAsync("share_prefs_save", new { key, pinned }));

    public static async Task<Prefs> SaveMutedAsync(string key, bool muted) => ReadPrefs(await Auth.PostAsync("share_prefs_save", new { key, muted }));

    public static async Task<Prefs> SaveStarAsync(string id, bool on) => ReadPrefs(await Auth.PostAsync("share_prefs_save", new { star = id, on }));

    private static Prefs ReadPrefs(JsonElement reply) =>
        reply.TryGetProperty("prefs", out var prefs) && prefs.ValueKind == JsonValueKind.Object ? prefs.Deserialize<Prefs>() ?? new() : new();

    public static string FileUrl(string id, int n) => "api.php?a=share_download&id=" + Uri.EscapeDataString(id) + "&n=" + n;

    public static string UploadUrl(string id, int n, string name, int part, bool last) =>
        "api.php?a=share_upload&id=" + id + "&n=" + n + "&name=" + Uri.EscapeDataString(name) + "&part=" + part + "&last=" + (last ? "1" : "0");

    public static Task<byte[]> DownloadAsync(string id, int n) => Auth.BytesAsync(FileUrl(id, n));
}
