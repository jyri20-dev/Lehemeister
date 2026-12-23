using System.Text.Json;
using DxfSorter.Chat;
using Microsoft.JSInterop;

namespace DxfSorter.Web.Services;

/// <summary>Vestluse lehe tegevus (vestluse võti või sõnum, lisaväärtus nt emotikon või olek).</summary>
public sealed record ChatCommand(string Name, string Key = "", ChatItem Item = null, string Value = "");

/// <summary>Mitu loendis märgitud rida korraga: kustutamine, taastamine arhiivist või arhiveerimine.</summary>
public sealed record ChatBulk(bool Delete, bool Restore, IReadOnlyList<ChatItem> Items, IReadOnlyList<string> Rows, bool Threads);

/// <summary>Sõnumile lisatud fail; fail ise jääb brauserisse (vestlused.js), siin ainult andmed.</summary>
public sealed class PickedFile
{
    public string key { get; set; } = "";
    public string name { get; set; } = "";
    public long size { get; set; }
    public string type { get; set; } = "";
    /// <summary>Pildi eelvaate aadress (blob:), muidu tühi.</summary>
    public string url { get; set; } = "";
}

/// <summary>Kirjutamisel olev sõnum: iga vestlus hoiab oma mustandit, kuni see on saadetud.</summary>
public sealed class ChatDraft
{
    public string Text { get; set; } = "";
    public string Subject { get; set; } = "";
    public bool SubjectOpen { get; set; }
    public string ReplyId { get; set; } = "";
    public bool Suggestion { get; set; }
    /// <summary>1.17.0: saaja konto töötaja, kellele otsesõnum läheb; tühi = kogu kontole.</summary>
    public string ToOperator { get; set; } = "";
    public List<PickedFile> Files { get; } = new();
    public bool Sending { get; set; }
    public double Progress { get; set; }
    public string Error { get; set; } = "";
    /// <summary>Sõnum, mida mustand jätkab: jääb paika esimesest klahvivajutusest või manusest, kuni saadetud või tühjendatud,
    /// et vahepeal saabunud sõnum vastust mujale ei viiks. null = veel määramata, "" = uus teema.</summary>
    public string TargetId { get; set; }
    public string TargetThread { get; set; } = "";
    /// <summary>Saatmise tunnus püsib, kuni mustand ei muutu: kordussaatmine ei tekita siis teist sõnumit.</summary>
    public string SendId { get; set; } = "";
    public string SendSignature { get; set; } = "";
    public bool HasContent => !string.IsNullOrEmpty(Text) || Files.Count > 0;
}

/// <summary>Äsja saadetud sõnum: mis vestlusest ja teemast saadeti (kasutaja võib vahepeal mujale olla läinud).</summary>
public sealed record ChatSent(string Key, string Thread, string Id);

/// <summary>
/// Vestluste ja postkasti andmed brauseris (1.16.0): laadimine, pidev värskendamine (share_live / share_unread), märgutuli ja
/// kõik tegevused. Rühmitamine ja vastamise reeglid tulevad Windowsiga ühisest mudelist (DxfSorter.Core ChatBoard).
/// </summary>
public sealed class ChatStore : IDisposable
{
    private const string AlreadySent = "Sõnum on juba saadetud.";
    private readonly IJSRuntime js;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, ChatApi.Message> raw = new(StringComparer.Ordinal);
    private List<ChatItem> items = new();
    private ChatApi.Prefs prefs = new();
    private Dictionary<string, string> topicNames = new(StringComparer.Ordinal);
    private DateTime peopleAt = DateTime.MinValue;
    private string stamp = "", reads = "";
    private DateTime loadedAt = DateTime.MinValue;
    private string latestId = "";
    private long latestTime;
    private string forwardId = "", forwardSignature = "";
    private string noteSignature = "";
    private ChatDraft note;
    private int requested, fetched;
    private int serverUnread = -1;
    private int published = -1;
    private bool visible = true;
    private bool started;
    private string typingKey = "";
    private DateTime typingAt = DateTime.MinValue;

    public ChatStore(IJSRuntime js, Auth.UserInfo user)
    {
        this.js = js;
        Me = user.email ?? "";
        MyName = user.Shown ?? Me;
        Operators = user.operators ?? new();
        Board = new ChatBoard(Me, Array.Empty<ChatItem>());
    }

    public string Me { get; }
    public string MyName { get; private set; }
    /// <summary>Konto all olevad operaatorid (valivad sõnumile oma nime).</summary>
    public IReadOnlyList<string> Operators { get; private set; }

    /// <summary>Administraator muutis sama konto nime või operaatoreid (Auth.RefreshAsync).</summary>
    public void UpdateUser(Auth.UserInfo user)
    {
        if (user == null) return;
        var name = user.Shown ?? Me;
        var operators = user.operators ?? new();
        if (name == MyName && operators.SequenceEqual(Operators)) return;
        MyName = name;
        Operators = operators;
        // 1.17.0: nime ei valita kellegi eest (jagatud kontol kirjutab mitu inimest): valimata nimi küsitakse saatmisel.
        if (!Operators.Contains(Operator)) Operator = "";
        Changed?.Invoke();
    }
    public string Operator { get; private set; } = "";
    public ChatBoard Board { get; private set; }

    /// <summary>1.17.0: otsevestluse teise poole konto töötajad (sõnumi saab adresseerida ühele neist); muidu tühi.</summary>
    public IReadOnlyList<string> OperatorsOf(ChatConversation conversation)
    {
        if (conversation == null || conversation.Kind != ChatKind.Direct) return Array.Empty<string>();
        var other = conversation.Members.FirstOrDefault();
        if (string.IsNullOrEmpty(other) || ChatText.Same(other, Me)) return Array.Empty<string>();
        return People.FirstOrDefault(p => ChatText.Same(p.email, other))?.operators ?? (IReadOnlyList<string>)Array.Empty<string>();
    }
    public bool Loaded { get; private set; }
    public bool Loading { get; private set; }
    public bool Offline { get; private set; }
    public string Error { get; private set; } = "";
    /// <summary>NAS-i vestluse versioon: 2 = reaktsioonid, „kirjutab“, kohalolek, kinnitamine ja tärnid.</summary>
    public int Chat { get; private set; }
    public bool Modern => Chat >= 2;
    public List<ChatApi.Person> People { get; private set; } = new();
    public List<ChatApi.Topic> Topics { get; private set; } = new();
    public HashSet<string> Online { get; private set; } = new(FoldComparer.Instance);
    public List<ChatApi.Typing> Typing { get; private set; } = new();
    public int Unread => Loaded ? Board.Unread : Math.Max(serverUnread, 0);
    public bool Sound { get; private set; } = true;
    /// <summary>Kas vestluse leht on parajasti näha (muidu küsitakse harvem ja ainult märgutuld).</summary>
    public bool Active { get; private set; }
    /// <summary>Avatud vestlus (selle uute sõnumite kohta heli ei tehta).</summary>
    public string OpenKey { get; set; } = "";
    /// <summary>Postkastist avatud teema (ka selle uute sõnumite kohta heli ei tehta).</summary>
    public string OpenThread { get; set; } = "";
    public Dictionary<string, ChatDraft> Drafts { get; } = new(StringComparer.Ordinal);
    public IEnumerable<ChatItem> Items => items;

    public event Action Changed;
    public event Action UnreadChanged;
    public event Action<string, bool> Toast;
    /// <summary>Avatud rühmavestlus sai uue võtme (lisati liige): vana võti, uus võti.</summary>
    public event Action<string, string> Moved;

    /// <summary>Kanali nimi, alamteemal "Kanal › Teema".</summary>
    public string TopicName(string id) => topicNames.TryGetValue(id, out var name) ? name : id;

    public static bool IsExpected(Exception ex) => ex is AuthException || ex is HttpRequestException || ex is JsonException
        || ex is TaskCanceledException || ex is NotSupportedException || ex is KeyNotFoundException || ex is JSException;

    public async Task StartAsync()
    {
        if (started) return;
        started = true;
        try
        {
            Sound = await js.InvokeAsync<string>("lmChat.load", "heli") != "0";
            var saved = await js.InvokeAsync<string>("lmChat.load", "operaator") ?? "";
            Operator = Operators.Contains(saved) ? saved : "";
        }
        catch (JSException)
        {
        }
        try
        {
            await PollUnreadAsync();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
        }
        _ = PollAsync();
    }

    /// <summary>Vestluse leht näidati või peideti.</summary>
    public async Task SetActiveAsync(bool active)
    {
        if (Active == active) return;
        Active = active;
        if (active) await ReloadAsync();
    }

    // ---- Laadimine ----

    /// <summary>Laadib loendi uuesti. Korraga käib üks päring; samal ajal tulnud soovid ühendatakse üheks. False = ei õnnestunud.</summary>
    public async Task<bool> ReloadAsync()
    {
        var mine = ++requested;
        try
        {
            await gate.WaitAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        try
        {
            if (fetched >= mine) return true;
            var target = requested;
            if (!await FetchAsync()) return false;
            fetched = target;
            return true;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<bool> FetchAsync()
    {
        var ok = false;
        if (!Loaded)
        {
            Loading = true;
            Changed?.Invoke();
        }
        try
        {
            var (topics, chat) = await ChatApi.TopicsAsync();
            var list = ChatApi.ListAsync();
            var people = People.Count == 0 || DateTime.UtcNow - peopleAt > TimeSpan.FromMinutes(5) ? ChatApi.PeopleAsync() : null;
            var saved = chat >= 2 ? ChatApi.PrefsAsync() : null;
            var messages = await list;
            if (people != null)
            {
                People = await people;
                peopleAt = DateTime.UtcNow;
            }
            prefs = saved == null ? new ChatApi.Prefs() : await saved;
            Chat = chat;
            Topics = topics;
            var byId = topics.GroupBy(t => t.id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            topicNames = byId.Values.ToDictionary(t => t.id,
                t => !string.IsNullOrEmpty(t.parent) && byId.TryGetValue(t.parent, out var parent) ? parent.name + " › " + t.name : t.name, StringComparer.Ordinal);
            var known = new HashSet<string>(raw.Keys, StringComparer.Ordinal);
            var first = !Loaded;
            var before = Board;
            raw.Clear();
            foreach (var message in messages) raw[message.id] = message;
            Rebuild();
            Loaded = true;
            Offline = false;
            Error = "";
            loadedAt = DateTime.UtcNow;
            ok = true;
            if (!first)
            {
                Follow(before);
                Announce(known);
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Offline = ex is not AuthException;
            Error = ex is AuthException ? ex.Message : "NAS ei vasta.";
        }
        finally
        {
            Loading = false;
        }
        Changed?.Invoke();
        Publish();
        return ok;
    }

    /// <summary>Uue liikmega saab rühm uue võtme: avatud rühm, pooleli mustand ja (kui vana rühm kadus) kinnitamine ning
    /// vaigistus lähevad teemaga kaasa.</summary>
    private void Follow(ChatBoard before)
    {
        var flagsMoved = false;
        foreach (var old in before.Conversations.Where(c => c.Kind == ChatKind.Group).ToList())
        {
            var from = old.Key;
            var gone = Board.Find(from) == null;
            var draft = Drafts.GetValueOrDefault(from);
            var reply = draft == null || draft.ReplyId == "" ? null : items.FirstOrDefault(m => m.Id == draft.ReplyId);
            var thread = reply?.ThreadId ?? (draft?.TargetId != null ? draft.TargetThread : old.Latest?.ThreadId) ?? "";
            // Uue teema mustand jääb vana rühma juurde, kuni see rühm alles on.
            if (thread == "" || draft?.SubjectOpen == true)
            {
                if (!gone) continue;
                thread = old.Latest?.ThreadId ?? "";
            }
            var to = thread == "" ? "" : Board.KeyOfThread(thread);
            if (to == from || !to.StartsWith("g:", StringComparison.Ordinal)) continue;
            if (draft != null && (draft.HasContent || draft.ReplyId != "" || draft.SubjectOpen)
                && !(Drafts.TryGetValue(to, out var there) && there.HasContent))
            {
                Drafts[to] = draft;
                Drafts.Remove(from);
            }
            if (OpenKey == from)
            {
                OpenKey = to;
                typingKey = "";
                Moved?.Invoke(from, to);
            }
            if (gone && prefs.conversations.TryGetValue(from, out var flags) && (flags.pinned || flags.muted))
            {
                prefs.conversations.Remove(from);
                prefs.conversations[to] = flags;
                flagsMoved = true;
                _ = CarryFlagsAsync(from, to, flags);
            }
        }
        // Postkasti teema mustandid ("t:teema|võti").
        foreach (var name in Drafts.Keys.Where(n => n.StartsWith("t:", StringComparison.Ordinal)).ToList())
        {
            var at = name.IndexOf('|');
            var thread = name[2..at];
            var from = name[(at + 1)..];
            var to = from.StartsWith("g:", StringComparison.Ordinal) ? Board.KeyOfThread(thread) : "";
            var moved = "t:" + thread + "|" + to;
            if (to == from || !to.StartsWith("g:", StringComparison.Ordinal) || Drafts.ContainsKey(moved)) continue;
            Drafts[moved] = Drafts[name];
            Drafts.Remove(name);
        }
        if (flagsMoved) Rebuild();
    }

    private async Task CarryFlagsAsync(string from, string to, ChatApi.Flags flags)
    {
        await Run("Kinnituse ja vaigistuse ülekandmine ei õnnestunud:", async () =>
        {
            if (flags.pinned)
            {
                await ChatApi.SavePinnedAsync(to, true);
                await ChatApi.SavePinnedAsync(from, false);
            }
            if (flags.muted)
            {
                await ChatApi.SaveMutedAsync(to, true);
                await ChatApi.SaveMutedAsync(from, false);
            }
            prefs = await ChatApi.PrefsAsync();
        });
        Local();
    }

    private static ChatItem ToItem(ChatApi.Message m) => new()
    {
        Id = m.id,
        Thread = m.thread ?? "",
        ReplyTo = m.reply_to ?? "",
        Sent = DateTimeOffset.FromUnixTimeSeconds(m.time).LocalDateTime,
        FromEmail = m.from?.email ?? "",
        FromName = string.IsNullOrEmpty(m.from?.name) ? m.from?.email ?? "" : m.from.name,
        ToEmail = m.to?.email ?? "",
        ToName = m.to?.name ?? "",
        FromOperator = m.from?.Operator ?? "",
        ToOperator = m.to?.Operator ?? "",
        Title = m.title ?? "",
        Text = m.question ?? "",
        Topic = m.topic ?? "",
        GroupMembers = m.group_members?.ToList() ?? new(),
        Mine = m.mine,
        IsRead = m.read,
        Archived = m.archived,
        State = string.IsNullOrEmpty(m.state) ? "waiting" : m.state,
        StateBy = m.state_by ?? "",
        IsDrawing = m.kind == "drawing",
        IsPlain = m.plain,
        HasBend = m.bend != null,
        Suggestion = m.suggestion,
        Files = (m.files ?? new()).Select(f => new ChatFile { Index = f.n, Name = f.name ?? "", Size = f.size }).ToList(),
        Reactions = (m.reactions ?? new()).Select(r => new ChatReaction { Emoji = r.emoji, Name = r.name, Mine = r.mine }).ToList(),
        Seen = m.seen?.ToList() ?? new(),
        Source = m,
    };

    private void Rebuild()
    {
        items = raw.Values.Select(ToItem).ToList();
        var names = People.Where(p => !string.IsNullOrEmpty(p.email)).GroupBy(p => p.email, FoldComparer.Instance)
            .ToDictionary(g => g.Key, g => g.First().Shown, FoldComparer.Instance);
        Board = new ChatBoard(Me, items, names, topicNames,
            prefs.conversations.Where(p => p.Value.pinned).Select(p => p.Key),
            prefs.conversations.Where(p => p.Value.muted).Select(p => p.Key),
            prefs.stars);
    }

    private void Local()
    {
        Rebuild();
        Changed?.Invoke();
        Publish();
    }

    /// <summary>Uue sissetuleva sõnumi heli (mitte vaigistatud vestluses ega parajasti loetavas).</summary>
    private void Announce(HashSet<string> known)
    {
        var watching = Active && visible;
        var fresh = Board.Conversations.Where(c => !c.Muted && !(watching && c.Key == OpenKey))
            .SelectMany(c => c.Messages)
            .Any(m => !known.Contains(m.Id) && Board.IsUnread(m) && !(watching && m.ThreadId == OpenThread));
        if (fresh) Beep();
    }

    private void Beep()
    {
        if (Sound) _ = Invoke("lmChat.beep");
    }

    private void Publish()
    {
        var unread = Unread;
        if (unread == published) return;
        published = unread;
        _ = Invoke("lmChat.title", unread);
        UnreadChanged?.Invoke();
    }

    private async Task Invoke(string name, params object[] args)
    {
        try
        {
            await js.InvokeVoidAsync(name, args);
        }
        catch (Exception ex) when (ex is JSException || ex is TaskCanceledException || ex is JSDisconnectedException || ex is InvalidOperationException)
        {
        }
    }

    // ---- Värskendamine ----

    private async Task LiveAsync()
    {
        var live = await ChatApi.LiveAsync();
        var online = new HashSet<string>(live.online, FoldComparer.Instance);
        var presence = !Online.SetEquals(online)
            || !live.typing.Select(t => t.key + "|" + t.name).SequenceEqual(Typing.Select(t => t.key + "|" + t.name));
        Online = online;
        Typing = live.typing;
        // Uus sisu: kohe. Ainult loetuks märkimised või eelistused: kuni iga 15 s (NAS-i koormus). Tempel läheb kirja alles
        // õnnestunud laadimise järel, et vahele jäänud värskendus ei peidaks uusi sõnumeid.
        if (live.stamp != stamp || live.reads != reads && DateTime.UtcNow - loadedAt >= TimeSpan.FromSeconds(15))
        {
            if (!await ReloadAsync()) return;
            stamp = live.stamp;
            reads = live.reads;
        }
        else if (presence || Offline)
        {
            Offline = false;
            Changed?.Invoke();
        }
    }

    private async Task PollUnreadAsync()
    {
        var (unread, latest) = await ChatApi.UnreadAsync();
        var first = serverUnread < 0;
        // Uus sõnum võib tulla ka siis, kui lugemata hulk ei muutu (üks loeti mujal ja teine tuli juurde): NAS-i "latest" on uusim
        // lugemata sõnum serveri aja järgi, vaigistatud vestlused välja arvatud.
        var arrived = !first && latest != null && (latest.time > latestTime || latest.time == latestTime && latest.id != latestId);
        if (Loaded && (!first && unread != serverUnread || arrived) && !await ReloadAsync()) return;
        if (!Loaded && arrived) Beep();
        serverUnread = unread;
        if (latest != null && latest.time >= latestTime)
        {
            latestId = latest.id;
            latestTime = latest.time;
        }
        Publish();
    }

    private async Task PollAsync()
    {
        var live = DateTime.MinValue;
        var unread = DateTime.UtcNow;
        var full = DateTime.UtcNow;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(1000, stop.Token);
                if (Auth.User == null || !ChatText.Same(Auth.User.email, Me)) continue;
                try
                {
                    var shown = await js.InvokeAsync<bool>("lmChat.visible", stop.Token);
                    var returned = shown && !visible;
                    visible = shown;
                    // Aken tuli jälle ette: avatud vestlus märgib uued sõnumid loetuks.
                    if (returned && Active) Changed?.Invoke();
                    var now = DateTime.UtcNow;
                    var watching = Active && visible;
                    if (watching && !Loaded)
                    {
                        if (now - full >= TimeSpan.FromSeconds(5))
                        {
                            full = now;
                            await ReloadAsync();
                        }
                    }
                    else if (watching && Modern)
                    {
                        if (now - live >= TimeSpan.FromSeconds(3))
                        {
                            live = now;
                            await LiveAsync();
                        }
                    }
                    else
                    {
                        if (now - unread >= TimeSpan.FromSeconds(watching ? 10 : 30))
                        {
                            unread = now;
                            await PollUnreadAsync();
                        }
                        if (watching && now - full >= TimeSpan.FromSeconds(30))
                        {
                            full = now;
                            await ReloadAsync();
                        }
                    }
                }
                catch (Exception ex) when (IsExpected(ex))
                {
                    if (!Offline && ex is HttpRequestException)
                    {
                        Offline = true;
                        Changed?.Invoke();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        catch (JSDisconnectedException)
        {
        }
    }

    // ---- Tegevused ----

    /// <summary>Käivitab tegevuse; veast teatab paremas alanurgas. True = õnnestus.</summary>
    private async Task<bool> Run(string failure, Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            Toast?.Invoke(failure + " " + ex.Message, false);
            return false;
        }
    }

    public void Notify(string text, bool ok = true) => Toast?.Invoke(text, ok);

    public async Task MarkReadAsync(IEnumerable<string> ids)
    {
        var list = ids.Where(id => raw.TryGetValue(id, out var m) && !m.read).Distinct().ToList();
        if (list.Count == 0) return;
        foreach (var id in list) raw[id].read = true;
        Local();
        await Run("Loetuks ei saanud märkida:", async () =>
        {
            if (Modern) await ChatApi.MarkReadAsync(list);
            else foreach (var id in list) await ChatApi.GetAsync(id);
        });
    }

    public Task ReactAsync(ChatItem item, string emoji) => Run("Reaktsiooni ei saanud lisada:", async () =>
    {
        var mine = item.Reactions.FirstOrDefault(r => r.Mine)?.Emoji;
        var message = await ChatApi.ReactAsync(item.Id, mine == emoji ? "" : emoji);
        if (message != null && raw.ContainsKey(message.id))
        {
            raw[message.id] = message;
            Local();
        }
    });

    public Task PinAsync(string key, bool pinned) => Run("Kinnitamine ei õnnestunud:", async () =>
    {
        prefs = await ChatApi.SavePinnedAsync(key, pinned);
        Local();
    });

    public Task MuteAsync(string key, bool muted) => Run("Vaigistamine ei õnnestunud:", async () =>
    {
        prefs = await ChatApi.SaveMutedAsync(key, muted);
        Local();
    });

    public Task StarAsync(string id, bool on) => Run("Tärni ei saanud muuta:", async () =>
    {
        prefs = await ChatApi.SaveStarAsync(id, on);
        Local();
    });

    public Task<bool> SetStateAsync(ChatItem item, string state) => Run("Olekut ei saanud muuta:", async () =>
    {
        await ChatApi.StateAsync(item.Id, state, Operator);
        var thread = item.ThreadId;
        var by = MyName + (Operator == "" ? "" : " · " + Operator);
        foreach (var message in raw.Values.Where(m => (string.IsNullOrEmpty(m.thread) ? m.id : m.thread) == thread))
        {
            message.state = state;
            message.state_by = by;
        }
        Local();
        await ReloadAsync();
    });

    public async Task<bool> ArchiveAsync(IReadOnlyList<ChatItem> targets, bool archived)
    {
        var ok = await Run(archived ? "Arhiveerimine ei õnnestunud:" : "Taastamine ei õnnestunud:", async () =>
        {
            foreach (var target in targets)
            {
                await ChatApi.ArchiveAsync(target.Id, archived);
                if (raw.TryGetValue(target.Id, out var message)) message.archived = archived;
            }
        });
        Local();
        await ReloadAsync();
        return ok;
    }

    public async Task<bool> DeleteAsync(IReadOnlyList<ChatItem> targets)
    {
        var ok = await Run("Kustutamine ei õnnestunud:", async () =>
        {
            foreach (var target in targets)
            {
                await ChatApi.DeleteAsync(target.Id);
                raw.Remove(target.Id);
            }
        });
        Local();
        await ReloadAsync();
        return ok;
    }

    public void SetSound(bool on)
    {
        Sound = on;
        _ = Invoke("lmChat.save", "heli", on ? "1" : "0");
        if (on) Beep();
    }

    public void SetOperator(string name)
    {
        Operator = name ?? "";
        _ = Invoke("lmChat.save", "operaator", Operator);
    }

    public async Task TypingAsync(ChatConversation conversation, bool ended)
    {
        if (!Modern || conversation == null) return;
        if (!ended && conversation.Key == typingKey && DateTime.UtcNow - typingAt < TimeSpan.FromSeconds(3)) return;
        if (ended && typingKey != conversation.Key) return;
        typingKey = ended ? "" : conversation.Key;
        typingAt = DateTime.UtcNow;
        object body = conversation.Kind switch
        {
            ChatKind.Channel => new { topic = conversation.TopicId, stop = ended },
            ChatKind.Group => new { members = conversation.Members, stop = ended },
            _ => new { to = conversation.Members.FirstOrDefault() ?? "", stop = ended },
        };
        try
        {
            await ChatApi.TypingAsync(body);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
        }
    }

    public static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss-", System.Globalization.CultureInfo.InvariantCulture)
        + Guid.NewGuid().ToString("N").Substring(0, 8);

    /// <summary>Jätab mustandile meelde, mis sõnumit see jätkab (esimesest klahvivajutusest või manusest, kuni tühjaks saab).</summary>
    public void Anchor(ChatConversation conversation, ChatDraft draft, ChatItem threadReply)
    {
        if (draft == null || conversation == null) return;
        if (!draft.HasContent)
        {
            draft.TargetId = null;
            draft.TargetThread = "";
            return;
        }
        if (draft.TargetId != null) return;
        var anchor = threadReply ?? conversation.Latest;
        draft.TargetId = anchor?.Id ?? "";
        draft.TargetThread = anchor?.ThreadId ?? "";
    }

    /// <summary>Mustandi meelde jäetud sõnum; kui see kustutati, sama teema viimane. null = uus teema.</summary>
    public ChatItem Target(ChatDraft draft) => string.IsNullOrEmpty(draft?.TargetId) ? null
        : items.FirstOrDefault(m => m.Id == draft.TargetId) ?? items.Where(m => m.ThreadId == draft.TargetThread).OrderBy(m => m.Sent).LastOrDefault();

    private async Task RefreshPeopleAsync()
    {
        try
        {
            People = await ChatApi.PeopleAsync();
            peopleAt = DateTime.UtcNow;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
        }
    }

    /// <summary>Jätab saajatest välja need, kes pole enam aktiivsed NAS-i kasutajad.</summary>
    private List<string> StillActive(List<string> recipients) => recipients == null || People.Count == 0 ? recipients
        : recipients.Where(r => People.Any(p => ChatText.Same(p.email, r))).ToList();

    /// <summary>Saadab mustandi: failid osadena, siis sõnum. Tagastab saadetud sõnumi tunnuse; vea korral null ja mustand jääb
    /// veateatega alles.</summary>
    public async Task<string> SendAsync(ChatConversation conversation, ChatDraft draft, ChatItem threadReply)
    {
        if (draft.Sending || conversation == null) return null;
        var text = (draft.Text ?? "").Trim();
        var subject = draft.SubjectOpen ? (draft.Subject ?? "").Trim() : "";
        if (text == "" && draft.Files.Count == 0) return null;
        if (ChatBoard.ByteLength(text) > ChatBoard.TextByteLimit || ChatBoard.ByteLength(subject) > ChatBoard.TitleByteLimit)
        {
            draft.Error = "Tekst on liiga pikk – lühenda enne saatmist.";
            Changed?.Invoke();
            return null;
        }
        if (Operators.Count > 0 && Operator == "")
        {
            draft.Error = "Vali enne oma nimi (Saadan nimel).";
            Changed?.Invoke();
            return null;
        }
        // 1.17.0: otsesõnum ühele saaja konto töötajale ("Kellele"); rühmas ja kanalil seda ei ole.
        var toOperator = conversation.Kind == ChatKind.Direct && OperatorsOf(conversation).Contains(draft.ToOperator ?? "") ? draft.ToOperator : "";
        Anchor(conversation, draft, threadReply);
        draft.Sending = true;
        draft.Progress = 0;
        draft.Error = "";
        Changed?.Invoke();
        var files = draft.Files.ToList();
        var id = "";
        try
        {
            if (conversation.Kind == ChatKind.Group) await RefreshPeopleAsync();
            var replyId = draft.ReplyId;
            var reply = replyId != "" ? items.FirstOrDefault(m => m.Id == replyId) ?? threadReply : Target(draft) ?? threadReply;
            // Uue teemana alustatud mustand ei jätka vahepeal saabunud sõnumi teemat.
            var plan = Board.PlanReply(conversation, reply, subject != "" ? subject : reply == null ? "" : null);
            var recipients = StillActive(plan.Recipients);
            var signature = string.Join("\n", conversation.Key, text, subject, replyId, draft.TargetId, draft.Suggestion, Operator, toOperator,
                string.Join("|", files.Select(f => f.key)));
            if (signature != draft.SendSignature)
            {
                draft.SendId = NewId();
                draft.SendSignature = signature;
            }
            id = draft.SendId;
            long total = files.Sum(f => Math.Max(1, f.size)), done = 0;
            for (var n = 0; n < files.Count; n++)
            {
                var file = files[n];
                var parts = (int)Math.Max(1, (file.size + ChatApi.PartSize - 1) / ChatApi.PartSize);
                for (var part = 0; part < parts; part++)
                {
                    var start = (long)part * ChatApi.PartSize;
                    var end = Math.Min(file.size, start + ChatApi.PartSize);
                    var error = await js.InvokeAsync<string>("lmChat.uploadPart", file.key,
                        ChatApi.UploadUrl(id, n, file.name, part, part == parts - 1), start, end);
                    if (!string.IsNullOrEmpty(error)) throw new AuthException(error);
                    done += Math.Max(1, end - start);
                    draft.Progress = (double)done / total;
                    Changed?.Invoke();
                }
            }
            await ChatApi.SendAsync(new
            {
                id,
                @operator = Operator,
                to = plan.ToEmail,
                to_operator = toOperator,
                recipients,
                group = conversation.Kind == ChatKind.Group,
                topic = plan.Topic,
                title = plan.Title,
                question = text,
                suggestion = draft.Suggestion && conversation.Kind == ChatKind.Direct,
                reply_to = plan.ReplyTo,
                version = WebApp.Version,
                computer = "Brauser",
                job = new { plain = true, kind = "drawing" },
            });
        }
        catch (AuthException ex) when (ex.Message == AlreadySent)
        {
            // Vanem NAS: eelmine katse jõudis kohale, ainult vastus läks kaduma.
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            draft.Error = "Saatmine ebaõnnestus: " + ex.Message;
            draft.Sending = false;
            Changed?.Invoke();
            return null;
        }
        foreach (var file in files) await Invoke("lmChat.remove", file.key);
        draft.Files.Clear();
        draft.Text = "";
        draft.Subject = "";
        draft.SubjectOpen = false;
        draft.ReplyId = "";
        draft.Suggestion = false;
        draft.TargetId = null;
        draft.TargetThread = "";
        draft.SendId = draft.SendSignature = "";
        typingKey = "";
        draft.Sending = false;
        await ReloadAsync();
        return id;
    }

    /// <summary>Osalejate lisamine: teade saadetakse uude rühma, mis jätkab vestlust. Tagastab uue vestluse võtme.</summary>
    public async Task<string> AddMembersAsync(ChatConversation conversation, IReadOnlyList<string> added)
    {
        if (conversation == null || added == null || added.Count == 0) return null;
        var members = conversation.Members.Concat(added).Select(ChatBoard.Fold)
            .Where(m => m != "" && m != ChatBoard.Fold(Me)).Distinct(StringComparer.Ordinal).ToList();
        var group = new ChatConversation
        {
            Key = ChatBoard.GroupKey(members.Append(Me)),
            Kind = ChatKind.Group,
            Members = members,
            Messages = conversation.Messages,
        };
        var names = string.Join(", ", added.Select(a => Board.PersonName(a)));
        var signature = group.Key + "\n" + names;
        if (note == null || noteSignature != signature)
        {
            note = new ChatDraft { Text = ChatBoard.CutBytes("➕ Lisasin vestlusesse: " + names, ChatBoard.TextByteLimit) };
            noteSignature = signature;
        }
        var sending = note;
        if (await SendAsync(group, sending, null) != null)
        {
            note = null;
            return group.Key;
        }
        Toast?.Invoke(sending.Error, false);
        return null;
    }

    /// <summary>Edastamine: uus teema teisele vestlusele koos manuste ja Painutuse seadistusega.</summary>
    public async Task<bool> ForwardAsync(ChatItem original, ChatConversation target, string text)
    {
        var title = ChatBoard.CutBytes(original.Title, ChatBoard.TitleByteLimit);
        // Vanem NAS (enne 1.16.0) ei kopeeri manuseid teise kanalisse ega kanali ja vestluse vahel.
        if (!Modern && original.Files.Count > 0 && (original.Topic ?? "") != (Board.PlanReply(target, null, title).Topic ?? ""))
        {
            Toast?.Invoke("Vanem NAS-i server ei saa faile kanali ja vestluse vahel edastada. Laadi fail alla ja lisa see uude sõnumisse või uuenda server.", false);
            return false;
        }
        var signature = string.Join("\n", original.Id, target.Key, text, Operator);
        if (signature != forwardSignature)
        {
            forwardId = NewId();
            forwardSignature = signature;
        }
        return await Run("Edastamine ei õnnestunud:", async () =>
        {
            if (target.Kind == ChatKind.Group) await RefreshPeopleAsync();
            var plan = Board.PlanReply(target, null, title);
            var (_, job) = await ChatApi.GetAsync(original.Id);
            try
            {
                await ChatApi.SendAsync(new
                {
                    id = forwardId,
                    @operator = Operator,
                    to = plan.ToEmail,
                    recipients = StillActive(plan.Recipients),
                    group = target.Kind == ChatKind.Group,
                    topic = plan.Topic,
                    title = plan.Title,
                    question = ChatBoard.CutBytes(text, ChatBoard.TextByteLimit),
                    suggestion = false,
                    reply_to = "",
                    version = WebApp.Version,
                    computer = "Brauser",
                    reuse_files = original.Files.Count > 0 ? original.Id : "",
                    forward = true,
                    job = job.HasValue ? (object)job.Value : new { plain = true, kind = "drawing" },
                });
            }
            catch (AuthException ex) when (ex.Message == AlreadySent)
            {
            }
            forwardSignature = "";
            await ReloadAsync();
        });
    }

    public void Dispose()
    {
        stop.Cancel();
        foreach (var file in Drafts.Values.SelectMany(d => d.Files).ToList()) _ = Invoke("lmChat.remove", file.key);
        Drafts.Clear();
        _ = Invoke("lmChat.title", 0);
    }
}
