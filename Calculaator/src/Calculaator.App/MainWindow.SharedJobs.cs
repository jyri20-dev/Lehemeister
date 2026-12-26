using FinestSteelCalculator.App.Wpf.Models;
using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.App.Wpf.Views;
using FinestSteelCalculator.Core.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf
{
    /// <summary>
    /// Ühised tööd serveris (serverirežiimis): Fail → „Ühised tööd serveris…” (Ctrl+Shift+O) ja „Salvesta serverisse” (Ctrl+Shift+S).
    /// Avatud töö jäetakse meelde (id, versioon, nimi), lukk võetakse ja seda pikendatakse iga 60 s; Uus, Ava ja sulgemine vabastavad luku.
    /// Salvestus saadab oodatava versiooni: 409 = keegi salvestas vahepeal (koopia / üle / loobu), 423 = teise lukus (koopia / loobu).
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>Avatud ühine töö; ReadOnly = teise kasutaja lukus, serverisse ainult koopiana.</summary>
        internal sealed record SharedJobState(string Id, long Revision, string Name, string Client, string Author, bool ReadOnly);

        private SharedJobState? _sharedJob;
        private string? _localProjectPath;
        private SharedProjectsClient? _sharedClient;
        private DispatcherTimer? _sharedLockTimer;
        private bool _sharedBusy;
        private static readonly RoutedCommand SharedJobsCommand = new("SharedJobs", typeof(MainWindow));
        private static readonly RoutedCommand SaveToServerCommand = new("SaveToServer", typeof(MainWindow));

        /// <summary>Praeguse ühise töö id (pakkumise projectId); null = kohalik töö.</summary>
        internal string? CurrentSharedJobId => _sharedJob?.Id;

        private void InitSharedJobs()
        {
            bool server = _settingsRepo.UsesSharedServer;
            var visibility = server ? Visibility.Visible : Visibility.Collapsed;
            MenuSharedJobs.Visibility = visibility;
            MenuSaveToServer.Visibility = visibility;
            SharedJobsSeparator.Visibility = visibility;
            if (!server) return;   // kohalik režiim: kõik nagu enne
            CommandBindings.Add(new CommandBinding(SharedJobsCommand, (_, _) => MenuSharedJobs_Click(this, new RoutedEventArgs())));
            CommandBindings.Add(new CommandBinding(SaveToServerCommand, (_, _) => MenuSaveToServer_Click(this, new RoutedEventArgs())));
            InputBindings.Add(new KeyBinding(SharedJobsCommand, Key.O, ModifierKeys.Control | ModifierKeys.Shift));
            InputBindings.Add(new KeyBinding(SaveToServerCommand, Key.S, ModifierKeys.Control | ModifierKeys.Shift));
            Closed += (_, _) => ReleaseSharedJobOnExit();
            if (Application.Current != null) Application.Current.Exit += (_, _) => ReleaseSharedJobOnExit();
        }

        /// <summary>Serveri klient (luuakse esimesel kasutusel server.json järgi); null = seadistus puudub või on vigane (teade näidatud).</summary>
        private SharedProjectsClient? SharedClient()
        {
            if (_sharedClient != null) return _sharedClient;
            _sharedClient = SharedProjectsClient.FromUserConfig(out var error);
            if (_sharedClient == null)
                MessageBox.Show(this, error, Tr("Ühised tööd", "Shared jobs"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return _sharedClient;
        }

        private string SharedJobTitle(SharedJobState job)
            => $"{CurrentBrandName} — "
               + (job.ReadOnly ? Tr("Ühine töö (ainult vaatamiseks): ", "Shared job (read-only): ") : Tr("Ühine töö: ", "Shared job: "))
               + job.Name + (job.Author.Length > 0 ? " · " + job.Author : "");

        // ── Avamine ─────────────────────────────────────────────────────────────

        private async void MenuSharedJobs_Click(object sender, RoutedEventArgs e)
        {
            if (!_settingsRepo.UsesSharedServer || _sharedBusy) return;
            var client = SharedClient();
            if (client == null) return;
            var pick = SharedJobsWindow.Show(this, client, _sharedJob?.Id);
            if (pick != null) await OpenSharedJobAsync(pick.Item, pick.ReadOnly);
        }

        /// <summary>Ühise töö avamine id järgi (pakkumise seotud töö). false = ei avatud (teade näidatud).</summary>
        internal async Task<bool> OpenSharedJobByIdAsync(string id)
        {
            if (!_settingsRepo.UsesSharedServer || _sharedBusy) return false;
            var client = SharedClient();
            if (client == null) return false;
            try
            {
                var item = (await client.ListAsync()).FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                if (item == null)
                {
                    MessageBox.Show(this, Tr("Pakkumisega seotud ühist tööd serveris enam pole.", "The shared job linked to the quote is no longer on the server."),
                        Tr("Ühised tööd", "Shared jobs"), MessageBoxButton.OK, MessageBoxImage.Information);
                    return false;
                }
                bool readOnly = item.IsLockedByOther(client.User, DateTimeOffset.UtcNow);
                if (readOnly && MessageBox.Show(this, SharedJobsWindow.LockedMessage(item) + "\n\n" + Tr("Kas avad töö ainult vaatamiseks?", "Open the job read-only?"),
                        Tr("Ühised tööd", "Shared jobs"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return false;
                return await OpenSharedJobAsync(item, readOnly);
            }
            catch (SharedProjectsException ex)
            {
                MessageBox.Show(this, ex.Message, Tr("Ühised tööd", "Shared jobs"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        /// <summary>Lukk (kui mitte ainult vaatamiseks) → allalaadimine → sama laadimine mis .fsp failil → töö meelde ja luku pikendus.</summary>
        private async Task<bool> OpenSharedJobAsync(SharedProjectInfo item, bool readOnly)
        {
            var client = SharedClient();
            if (client == null) return false;
            if (!ConfirmReplaceWork(Tr("Ühise töö avamine", "Opening a shared job"))) return false;
            bool sameJobLocked = _sharedJob is { ReadOnly: false } current && current.Id == item.Id;
            bool lockedNow = false;
            _sharedBusy = true;
            try
            {
                TxtStatus.Text = Tr($"Avan ühist tööd „{item.Name}”…", $"Opening shared job „{item.Name}”…");
                if (!readOnly)
                {
                    var lockResult = await client.LockAsync(item.Id);
                    if (!lockResult.Acquired)
                    {
                        if (MessageBox.Show(this, SharedJobsWindow.LockedMessage(lockResult.Current ?? item) + "\n\n"
                                + Tr("Kas avad töö ainult vaatamiseks? Serverisse saab siis salvestada ainult koopiana.", "Open the job read-only? It can then only be saved to the server as a copy."),
                                Tr("Ühised tööd", "Shared jobs"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                        {
                            TxtStatus.Text = Tr("Ühist tööd ei avatud.", "The shared job was not opened.");
                            return false;
                        }
                        readOnly = true;
                    }
                    else lockedNow = true;
                }
                var download = await client.DownloadAsync(item.Id);
                ApplyLoadedProject(Encoding.UTF8.GetString(download.Content));

                var previous = _sharedJob;
                if (previous is { ReadOnly: false } && previous.Id != item.Id) _ = UnlockQuietAsync(previous.Id);
                _sharedJob = new SharedJobState(item.Id, download.Revision > 0 ? download.Revision : item.Revision, item.Name, item.Client, item.Author, readOnly);
                _localProjectPath = null;
                if (readOnly) _sharedLockTimer?.Stop(); else StartLockTimer();
                Title = SharedJobTitle(_sharedJob);
                MarkWorkSaved();
                TxtAutoSave.Text = Tr($"Serverist {DateTime.Now:HH:mm}", $"From server {DateTime.Now:HH:mm}");
                TxtStatus.Text = (readOnly ? Tr("Ühine töö avatud ainult vaatamiseks: ", "Shared job opened read-only: ") : Tr("Ühine töö avatud: ", "Shared job opened: "))
                                 + item.Name + (SharedState.HasMultipleBatches ? Tr($" Partiisid: {SharedState.Batches.Count}.", $" Batches: {SharedState.Batches.Count}.") : "");
                AppLogger.Log("Ühised tööd", $"Avatud „{item.Name}” ({item.Id}, versioon {_sharedJob.Revision}{(readOnly ? ", ainult vaatamiseks" : "")})");
                return true;
            }
            catch (Exception ex)   // nagu faili avamisel: iga laadimise viga teatesse, programm jääb tööle
            {
                if (lockedNow && !sameJobLocked) _ = UnlockQuietAsync(item.Id);
                AppLogger.LogException("Ühised tööd", ex, $"Ühise töö avamine: {item.Name} ({item.Id})");
                TxtStatus.Text = Tr("Ühise töö avamine ebaõnnestus.", "Opening the shared job failed.");
                MessageBox.Show(this, Tr("Ühise töö avamine ebaõnnestus:\n", "Opening the shared job failed:\n") + ex.Message,
                    Tr("Ühised tööd", "Shared jobs"), MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            finally { _sharedBusy = false; }
        }

        // ── Lukk ────────────────────────────────────────────────────────────────

        private void StartLockTimer()
        {
            if (_sharedLockTimer == null)
            {
                _sharedLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                _sharedLockTimer.Tick += async (_, _) => await RenewSharedLockAsync();
            }
            _sharedLockTimer.Stop();
            _sharedLockTimer.Start();
        }

        /// <summary>Luku pikendus (server hoiab 120 s). Kaotatud lukk või võrguviga ainult olekureale – salvestus otsustab ise (423 → koopia).</summary>
        private async Task RenewSharedLockAsync()
        {
            var job = _sharedJob;
            var client = _sharedClient;
            if (job == null || job.ReadOnly || client == null) { _sharedLockTimer?.Stop(); return; }
            try
            {
                var result = await client.LockAsync(job.Id);
                if (!result.Acquired && _sharedJob?.Id == job.Id)
                {
                    TxtStatus.Text = Tr("Ühise töö lukk läks üle: ", "The shared job lock was taken over: ") + SharedJobsWindow.LockedMessage(result.Current)
                                     + Tr(" Salvesta serverisse koopiana.", " Save to the server as a copy.");
                    AppLogger.Log("Ühised tööd", $"Lukk kadus: {job.Name} ({job.Id}) – {result.Current?.Lock?.User}");
                }
            }
            catch (SharedProjectsException ex)
            {
                TxtStatus.Text = Tr("Ühise töö lukku ei saanud pikendada: ", "Could not renew the shared job lock: ") + ex.Message.Split('\n')[0];
            }
        }

        /// <summary>Ühine töö lõpeb (Uus, Ava fail): lukk vabaks taustal.</summary>
        private void EndSharedJob()
        {
            var job = _sharedJob;
            _sharedJob = null;
            _sharedLockTimer?.Stop();
            if (job is { ReadOnly: false }) _ = UnlockQuietAsync(job.Id);
        }

        private async Task UnlockQuietAsync(string id)
        {
            var client = _sharedClient;
            if (client == null) return;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await client.UnlockAsync(id, cts.Token);
            }
            catch (Exception ex) when (ex is SharedProjectsException or OperationCanceledException)
            {
                AppLogger.Log("Ühised tööd", $"Lukku ei saanud vabastada ({id}): {ex.Message}");   // aegub serveris ise
            }
        }

        /// <summary>Akna sulgemine / programmi lõpp: lukk vabaks parima püüdlusega (kuni ~3 s); muidu aegub serveris 120 s pärast.</summary>
        private void ReleaseSharedJobOnExit()
        {
            var job = _sharedJob;
            _sharedJob = null;
            _sharedLockTimer?.Stop();
            if (job is not { ReadOnly: false } || _sharedClient is not { } client) return;
            try
            {
                var task = Task.Run(async () =>
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await client.UnlockAsync(job.Id, cts.Token);
                });
                task.Wait(TimeSpan.FromSeconds(3.5));
            }
            catch (Exception ex) { AppLogger.Log("Ühised tööd", $"Lukku ei saanud sulgemisel vabastada ({job.Id}): {ex.Message}"); }
        }

        // ── Salvestamine ────────────────────────────────────────────────────────

        private async void MenuSaveToServer_Click(object sender, RoutedEventArgs e)
        {
            if (!_settingsRepo.UsesSharedServer || _sharedBusy) return;
            if (AllBatchRowCount() == 0)
            {
                MessageBox.Show(this, "Pole midagi salvestada.", "Tühi", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var client = SharedClient();
            if (client == null) return;
            CommitFocusedField();

            bool sheetSettingsSynced;
            ProjectFile data;
            byte[] content;
            try
            {
                sheetSettingsSynced = _nestPage.SyncSheetSettingsForSave();
                data = CaptureProjectFile();
                AttachBatchesForSave(data);                      // kõik partiid samasse faili (nagu Salvesta projekt)
                content = JsonSerializer.SerializeToUtf8Bytes(data, _jsonOpts);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, Tr("Salvestamine ebaõnnestus:\n", "Saving failed:\n") + ex.Message, Tr("Viga", "Error"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (content.LongLength > SharedProjectsClient.MaxContentBytes)
            {
                MessageBox.Show(this, Tr("Töö on serveri jaoks liiga suur (üle 64 MB). Salvesta see failina.", "The job is too large for the server (over 64 MB). Save it as a file."),
                    Tr("Salvesta serverisse", "Save to server"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string clientName = data.ClientName ?? "";
            string summary = ProjectSummary(data);

            var job = _sharedJob;
            string id, name;
            long revision;
            if (job is { ReadOnly: false })
            {
                (id, name, revision) = (job.Id, job.Name, job.Revision);
            }
            else
            {
                string suggested = job != null ? CopyName(job.Name) : DefaultSharedJobName(clientName);
                var asked = SharedJobsWindow.AskName(this, suggested);
                if (asked == null) return;
                (id, name, revision) = (Guid.NewGuid().ToString(), asked, 0L);
            }

            _sharedBusy = true;
            try
            {
                TxtStatus.Text = Tr($"Salvestan serverisse: {name}…", $"Saving to server: {name}…");
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    var result = await client.SaveAsync(id, name, clientName, summary, revision, content);
                    if (result.Status == SharedProjectSaveStatus.Saved)
                    {
                        await OnSharedJobSavedAsync(client, result.Id, result.Revision, name, clientName, sheetSettingsSynced);
                        return;
                    }
                    var current = result.Current;
                    int choice;
                    if (result.Status == SharedProjectSaveStatus.Conflict)
                    {
                        string who = current is { ModifiedBy.Length: > 0 } ? current.ModifiedBy : Tr("Keegi", "Someone");
                        string when = current == null ? "" : $" ({SharedJobsWindow.LocalTime(current.ModifiedAt)})";
                        choice = SharedJobsWindow.Choose(this, Tr("Ühine töö muutus", "Shared job changed"),
                            Tr($"{who} salvestas selle töö vahepeal{when}.", $"{who} saved this job in the meantime{when}."),
                            Tr("Salvesta koopiana", "Save as copy"), Tr("Kirjuta üle", "Overwrite"), Tr("Loobu", "Cancel"));
                        if (choice == 1)
                        {
                            // Üle kirjutamine: serveri praegune versioon (409 keha; puudumisel loendist).
                            revision = current?.Revision ?? (await client.ListAsync()).FirstOrDefault(p => p.Id == id)?.Revision ?? revision;
                            continue;
                        }
                    }
                    else
                    {
                        choice = SharedJobsWindow.Choose(this, Tr("Töö on lukus", "Job is locked"), SharedJobsWindow.LockedMessage(current),
                            Tr("Salvesta koopiana", "Save as copy"), Tr("Loobu", "Cancel"));
                    }
                    if (choice != 0)
                    {
                        TxtStatus.Text = Tr("Serverisse salvestamine katkestati.", "Saving to the server was cancelled.");
                        return;
                    }
                    (id, name, revision) = (Guid.NewGuid().ToString(), CopyName(name), 0L);
                }
                TxtStatus.Text = Tr("Serverisse salvestamine ei õnnestunud (töö muutus korduvalt). Proovi uuesti.", "Saving to the server failed (the job kept changing). Try again.");
            }
            catch (SharedProjectsException ex)
            {
                AppLogger.Log("Ühised tööd", $"Salvestamine ebaõnnestus ({name}): {ex.Message}");
                TxtStatus.Text = Tr("Serverisse salvestamine ebaõnnestus.", "Saving to the server failed.");
                // Töö kustutati serverist: ühine töö lõpeb, järgmine „Salvesta serverisse” küsib nime ja loob uue.
                if (ex.StatusCode == System.Net.HttpStatusCode.NotFound && _sharedJob != null) EndSharedJob();
                MessageBox.Show(this, Tr("Serverisse salvestamine ebaõnnestus:\n", "Saving to the server failed:\n") + ex.Message,
                    Tr("Salvesta serverisse", "Save to server"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { _sharedBusy = false; }
        }

        private async Task OnSharedJobSavedAsync(SharedProjectsClient client, string id, long revision, string name, string clientName, bool sheetSettingsSynced)
        {
            var previous = _sharedJob;
            bool newJob = previous == null || previous.Id != id;
            _sharedJob = new SharedJobState(id, revision, name, clientName, newJob ? client.User : previous!.Author, false);
            if (newJob)
            {
                if (previous is { ReadOnly: false }) _ = UnlockQuietAsync(previous.Id);
                try
                {
                    var lockResult = await client.LockAsync(id);
                    if (!lockResult.Acquired) _sharedJob = _sharedJob with { ReadOnly = true };
                }
                catch (SharedProjectsException ex) { AppLogger.Log("Ühised tööd", $"Uue töö lukk ebaõnnestus ({id}): {ex.Message}"); }
                if (!_sharedJob.ReadOnly) StartLockTimer();
            }
            Title = SharedJobTitle(_sharedJob);
            MarkWorkSaved();
            TxtAutoSave.Text = Tr($"Serveris {DateTime.Now:HH:mm}", $"On server {DateTime.Now:HH:mm}");
            TxtStatus.Text = Tr($"Salvestatud serverisse: {name} (versioon {revision}).", $"Saved to server: {name} (version {revision}).");
            AppLogger.Log("Ühised tööd", $"Salvestatud „{name}” ({id}, versioon {revision})");
            if (!sheetSettingsSynced)
                MessageBox.Show(this, "Nestingu lehe parameetrid on vigased (punasega märgitud väljad); projekt salvestati seniste väärtustega.",
                    "Hoiatus", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private string CopyName(string name)
        {
            string suffix = Tr(" (koopia)", " (copy)");
            return (name.Length + suffix.Length > 200 ? name[..(200 - suffix.Length)] : name) + suffix;
        }

        /// <summary>Uue töö vaikenimi: avatud faili nimi, muidu klient + kuupäev.</summary>
        private string DefaultSharedJobName(string clientName)
        {
            if (!string.IsNullOrWhiteSpace(_localProjectPath)) return Path.GetFileNameWithoutExtension(_localProjectPath);
            return string.IsNullOrWhiteSpace(clientName)
                ? Tr($"Töö {DateTime.Now:dd.MM.yyyy HH:mm}", $"Job {DateTime.Now:dd.MM.yyyy HH:mm}")
                : $"{clientName.Trim()} {DateTime.Now:dd.MM.yyyy}";
        }

        /// <summary>Lühike sisu loendisse, nt „3 mm S355 · 2 lehte · 48 det.” (mitu partiid: „2 partiid · 3 mm S355, 5 mm S235 · …”).</summary>
        internal static string ProjectSummary(ProjectFile data)
        {
            var batches = new List<ProjectFile> { data };
            if (data.Batches != null) batches.AddRange(data.Batches.OfType<ProjectFile>());
            var materials = batches.Select(b =>
            {
                double? t = b.SelectedThicknessMm;
                if (t is not > 0)
                {
                    // Rea oma paksus (STEP/BOX), kui üldvalik puudub ja kõigil ridadel on sama paksus.
                    var own = (b.Rows ?? new()).Select(r => r.Thickness).Where(x => x > 0).Distinct().ToList();
                    t = own.Count == 1 ? own[0] : null;
                }
                string alloy = MaterialSelection.Alloy(b.SelectedMaterialMark);
                return ((t is double mm ? $"{mm:0.##} mm " : "") + alloy).Trim();
            }).Where(x => x.Length > 0).Distinct().ToList();
            int sheets = batches.Sum(b => b.Nesting?.Sheets?.Sum(s => Math.Max(1, s.RepeatCount)) ?? 0);
            int parts = batches.Sum(b => (b.Rows ?? new()).Sum(r => Math.Max(0, r.Quantity)));
            var pieces = new List<string>();
            if (batches.Count > 1) pieces.Add($"{batches.Count} partiid");
            if (materials.Count > 0) pieces.Add(string.Join(", ", materials.Take(3)) + (materials.Count > 3 ? "…" : ""));
            if (sheets > 0) pieces.Add(sheets == 1 ? "1 leht" : $"{sheets} lehte");
            pieces.Add($"{parts} det.");
            return string.Join(" · ", pieces);
        }
    }
}
