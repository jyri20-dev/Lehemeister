using FinestSteelCalculator.App.Wpf.Services;
using FinestSteelCalculator.Infrastructure.Persistence;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

using MessageBox = FinestSteelCalculator.App.Wpf.Services.LocalizedMessageBox;

namespace FinestSteelCalculator.App.Wpf.Views;

/// <summary>
/// Pakkumised serveris (serverirežiim): kõigi kasutajate pakkumised autoriga, filter „Kõik kasutajad / Ainult minu / Selle arvuti andmebaas”,
/// salvestus serverisse (number serverist, seotud ühine töö), saatmata muudatuste kordus värskendusel ja 409 konflikti valik.
/// Kohalikus režiimis siit midagi ei käivitu.
/// </summary>
public partial class QuoteHistoryPage
{
    private QuoteServerSync? _sync;
    private string _syncError = "";
    private bool _refreshing, _refreshAgain;
    private DispatcherTimer? _notesTimer;
    private QuoteRecord? _notesPending;

    private static string L(string et, string en) => DialogKit.L(et, en);

    /// <summary>Serverirežiim ja filter pole „Selle arvuti andmebaas”.</summary>
    private bool UseServerList => _serverMode && (CbOwner.SelectedItem as ComboBoxItem)?.Tag?.ToString() != "local";

    private void InitServerMode()
    {
        if (!_serverMode) return;
        CbOwner.Visibility = Visibility.Visible;
        ColAuthor.Visibility = Visibility.Visible;
    }

    private QuoteServerSync? Sync()
    {
        if (_sync != null) return _sync;
        var client = SharedProjectsClient.FromUserConfig(out var error);
        if (client == null) { _syncError = error; return null; }
        return _sync = new QuoteServerSync(_repo, client);
    }

    private Window? OwnerWindow => Window.GetWindow(this) ?? Application.Current?.MainWindow;

    private void CbOwner_SelectionChanged(object s, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        Refresh();
    }

    private async Task RefreshServerAsync()
    {
        if (_refreshing) { _refreshAgain = true; return; }
        var sync = Sync();
        if (sync == null) { ShowLocalFallback(_syncError); return; }
        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                string? status = (CbStatus.SelectedItem as ComboBoxItem)?.Tag?.ToString();
                bool onlyMine = (CbOwner.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "mine";
                string? selectedId = _selected?.ServerId;
                TxtCount.Text = L("Laen serverist…", "Loading from server…");
                try
                {
                    var (sent, conflicts, renumbered) = await sync.PushPendingAsync();   // saatmata pakkumised (server oli maas) uuesti
                    _quotes = await sync.ListAsync(string.IsNullOrEmpty(status) ? null : status, onlyMine);
                    QuotesGrid.ItemsSource = null;
                    QuotesGrid.ItemsSource = _quotes;
                    int unsynced = _quotes.Count(q => !q.Synced);
                    TxtCount.Text = L($"{_quotes.Count} pakkumist serveris", $"{_quotes.Count} quotes on the server")
                                    + (sent > 0 ? L($" · {sent} saadeti serverisse", $" · {sent} sent to the server") : "")
                                    + (unsynced > 0 ? L($" · {unsynced} saatmata", $" · {unsynced} not sent") : "")
                                    + (conflicts > 0 ? L($" · {conflicts} konfliktis (vali ja muuda uuesti)", $" · {conflicts} in conflict (select and edit again)") : "")
                                    + (renumbered.Count > 0 ? L(" · number muutus serveri järgi: ", " · number changed by the server: ") + string.Join(", ", renumbered) : "");
                    if (!string.IsNullOrEmpty(selectedId))
                        QuotesGrid.SelectedItem = _quotes.FirstOrDefault(q => string.Equals(q.ServerId, selectedId, StringComparison.OrdinalIgnoreCase));
                }
                catch (SharedProjectsException ex)
                {
                    ShowLocalFallback(ex.Message);
                }
                catch (Exception ex)   // nt kohaliku andmebaasi viga: teade olekureale, programm jääb tööle
                {
                    AppLogger.LogException("Pakkumine", ex, "Serveri pakkumiste värskendus");
                    TxtCount.Text = L("Pakkumiste laadimine ebaõnnestus: ", "Loading quotes failed: ") + ex.Message.Split('\n')[0];
                }
            } while (_refreshAgain);
        }
        finally { _refreshing = false; }
    }

    /// <summary>Server pole kättesaadav: selle arvuti andmebaas (vahemälu ja saatmata pakkumised).</summary>
    private void ShowLocalFallback(string reason)
    {
        string? status = (CbStatus.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        _quotes = _repo.LoadAll(string.IsNullOrEmpty(status) ? null : status);
        QuotesGrid.ItemsSource = null;
        QuotesGrid.ItemsSource = _quotes;
        TxtCount.Text = L($"{_quotes.Count} pakkumist selles arvutis · server pole kättesaadav: ", $"{_quotes.Count} quotes on this computer · server unavailable: ")
                        + reason.Split('\n')[0];
        AppLogger.Log("Pakkumine", "Serveri pakkumiste loend ebaõnnestus, näitan kohalikke: " + reason);
    }

    /// <summary>Uus pakkumine serverirežiimis: kohalikku tabelisse ja serverisse; seotud ühine töö (kui avatud).</summary>
    private async Task SaveNewServerQuoteAsync(QuoteRecord quote)
    {
        var sync = Sync();
        if (sync == null)
        {
            _repo.Save(quote);   // seadistus vigane: nagu kohalikus režiimis
            AppLogger.Log("Pakkumine", $"Salvestatud kohalikult (server seadistamata): {quote.QuoteNumber}");
            Refresh();
            MessageBox.Show(L($"Pakkumine {quote.QuoteNumber} salvestati ainult selles arvutis.\n\n{_syncError}", $"Quote {quote.QuoteNumber} was saved on this computer only.\n\n{_syncError}"),
                "Salvestatud", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        quote.ProjectId = (Application.Current?.MainWindow as MainWindow)?.CurrentSharedJobId;
        BtnNewQuote.IsEnabled = false;
        try
        {
            var result = await sync.SaveAsync(quote);
            AppLogger.Log("Pakkumine", $"Salvestatud: {quote.QuoteNumber} ({result.Outcome})");
            await HandleServerSaveAsync(sync, result, isNew: true);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Pakkumine", ex, "Pakkumise salvestamine");
            MessageBox.Show(L("Pakkumise salvestamine ebaõnnestus:\n", "Saving the quote failed:\n") + ex.Message, "Viga", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { BtnNewQuote.IsEnabled = true; }
        Refresh();
    }

    /// <summary>Salvestuse tulemus kasutajale; 409 → „Laadi serverist” / „Salvesta uuena” / „Loobu”.</summary>
    private async Task HandleServerSaveAsync(QuoteServerSync sync, QuoteServerSync.SaveResult result, bool isNew)
    {
        var quote = result.Quote;
        if (result.RenumberedFrom != null)
            TxtCount.Text = L($"Pakkumise number muutus serveri järgi: {result.RenumberedFrom} → {quote.QuoteNumber}",
                              $"Quote number changed by the server: {result.RenumberedFrom} → {quote.QuoteNumber}");
        switch (result.Outcome)
        {
            case QuoteServerSync.Outcome.Saved:
                if (isNew)
                    MessageBox.Show(L($"Pakkumine {quote.QuoteNumber} salvestatud serverisse!", $"Quote {quote.QuoteNumber} saved to the server!"),
                        "Salvestatud", MessageBoxButton.OK, MessageBoxImage.Information);
                break;
            case QuoteServerSync.Outcome.Offline:
                if (isNew)
                    MessageBox.Show(L($"Pakkumine {quote.QuoteNumber} salvestati ainult selles arvutis: server pole kättesaadav. See saadetakse serverisse järgmisel salvestusel või värskendusel (Uuenda).",
                            $"Quote {quote.QuoteNumber} was saved on this computer only: the server is unavailable. It is sent to the server on the next save or refresh."),
                        "Salvestatud", MessageBoxButton.OK, MessageBoxImage.Warning);
                else TxtCount.Text = L("Server pole kättesaadav – muudatus jäi saatmata (saadetakse värskendusel).", "Server unavailable – the change was not sent (sent on refresh).");
                break;
            case QuoteServerSync.Outcome.Failed:
                MessageBox.Show(L($"Pakkumine {quote.QuoteNumber} salvestati selles arvutis, aga server ei võtnud seda vastu:\n{result.Message}",
                        $"Quote {quote.QuoteNumber} was saved on this computer, but the server refused it:\n{result.Message}"),
                    "Pakkumine", MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
            case QuoteServerSync.Outcome.Conflict:
                var current = result.Current;
                string who = current is { ModifiedBy.Length: > 0 } ? current.ModifiedBy : L("Keegi", "Someone");
                string when = current == null ? "" : $" ({SharedJobsWindow.LocalTime(current.ModifiedAt)})";
                var owner = OwnerWindow;
                int choice = owner == null ? 2 : SharedJobsWindow.Choose(owner, L("Pakkumine muutus", "Quote changed"),
                    L($"{who} muutis pakkumist {quote.QuoteNumber} vahepeal{when}.", $"{who} changed quote {quote.QuoteNumber} in the meantime{when}."),
                    L("Laadi serverist", "Load from server"), L("Salvesta uuena", "Save as new"), L("Loobu", "Cancel"));
                try
                {
                    if (choice == 0)
                    {
                        await sync.ReloadAsync(quote);
                        TxtCount.Text = L($"Pakkumine {quote.QuoteNumber} laaditi serverist (sinu muudatus jäeti kõrvale).", $"Quote {quote.QuoteNumber} reloaded from the server (your change was discarded).");
                        if (ReferenceEquals(_selected, quote)) ShowSelectedDetail();
                        QuotesGrid.Items.Refresh();
                    }
                    else if (choice == 1)
                    {
                        var copy = await sync.SaveAsNewAsync(quote);
                        await HandleServerSaveAsync(sync, copy, isNew: true);
                        Refresh();
                    }
                    else TxtCount.Text = L($"Pakkumine {quote.QuoteNumber} jäi saatmata (konflikt).", $"Quote {quote.QuoteNumber} was not sent (conflict).");
                }
                catch (SharedProjectsException ex)
                {
                    MessageBox.Show(ex.Message, "Pakkumine", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                break;
        }
    }

    /// <summary>Serveri kirje read ja ajad (valimisel või avamisel). false = laadimine ebaõnnestus.</summary>
    private async Task<bool> LoadSelectedDetailAsync(QuoteRecord quote)
    {
        var sync = Sync();
        if (sync == null) { TxtCount.Text = _syncError; return false; }
        try
        {
            await sync.LoadDetailAsync(quote);
            if (ReferenceEquals(_selected, quote)) ShowSelectedDetail();
            QuotesGrid.Items.Refresh();
            return true;
        }
        catch (SharedProjectsException ex)
        {
            TxtCount.Text = ex.Message.Split('\n')[0];
            return false;
        }
        catch (Exception ex)   // nt kohaliku vahemälu viga: ära sulge programmi
        {
            AppLogger.LogException("Pakkumine", ex, "Serveri pakkumise laadimine");
            TxtCount.Text = L("Pakkumise laadimine ebaõnnestus: ", "Loading the quote failed: ") + ex.Message.Split('\n')[0];
            return false;
        }
    }

    private void ChangeServerQuoteStatus(QuoteRecord quote, string status)
    {
        if (!quote.RowsLoaded || quote.QuoteId <= 0 || quote.Status == status) return;   // read laadimata: muudatus pärast laadimist
        quote.Status = status;
        _repo.UpdateStatus(quote.QuoteId, status);
        MarkPending(quote);
        QuotesGrid.Items.Refresh();
        _ = PushEditAsync(quote);
    }

    /// <summary>Märkused: kohe kohalikku tabelisse, serverisse 2 s pärast viimast klahvivajutust.</summary>
    private void ChangeServerQuoteNotes(QuoteRecord quote, string notes)
    {
        if (!quote.RowsLoaded || quote.QuoteId <= 0 || quote.Notes == notes) return;
        quote.Notes = notes;
        _repo.Save(quote);
        MarkPending(quote);
        if (_notesPending != null && !ReferenceEquals(_notesPending, quote)) _ = PushEditAsync(_notesPending);
        _notesPending = quote;
        if (_notesTimer == null)
        {
            _notesTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _notesTimer.Tick += (_, _) =>
            {
                _notesTimer.Stop();
                var pending = _notesPending;
                _notesPending = null;
                if (pending != null) _ = PushEditAsync(pending);
            };
        }
        _notesTimer.Stop();
        _notesTimer.Start();
    }

    private void MarkPending(QuoteRecord quote)
    {
        quote.Synced = false;
        _repo.MarkUnsynced(quote.QuoteId);
    }

    /// <summary>Muudatus serverisse. Üks saatmine korraga ja juba saadetu vahelejätmine on <see cref="QuoteServerSync"/>-is (ka värskenduse kordus).</summary>
    private async Task PushEditAsync(QuoteRecord quote)
    {
        var sync = Sync();
        if (sync == null) return;
        try
        {
            var result = await sync.PushAsync(quote);
            await HandleServerSaveAsync(sync, result, isNew: false);
            QuotesGrid.Items.Refresh();
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Pakkumine", ex, "Pakkumise muudatuse saatmine");
            TxtCount.Text = L("Muudatuse saatmine ebaõnnestus: ", "Sending the change failed: ") + ex.Message.Split('\n')[0];
        }
    }

    private async Task DeleteServerQuoteAsync(QuoteRecord quote)
    {
        var sync = Sync();
        if (sync == null) { MessageBox.Show(_syncError, "Kustuta", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        try
        {
            await sync.DeleteAsync(quote);
            AppLogger.Log("Pakkumine", $"Kustutatud serverist: {quote.QuoteNumber} ({quote.ServerId})");
            _selected = null;
            Refresh();
        }
        catch (SharedProjectsException ex)
        {
            MessageBox.Show(ex.Message, "Kustuta", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            AppLogger.LogException("Pakkumine", ex, "Pakkumise kustutamine");
            MessageBox.Show(L("Kustutamine ebaõnnestus:\n", "Deleting failed:\n") + ex.Message, "Kustuta", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>„Ava kalkulatsioonis” serveri pakkumisel: read laaditakse; seotud ühise töö korral pakutakse terve töö avamist.
    /// true = jätka pakkumise ridade laadimisega, false = valmis (töö avati) või katkestati.</summary>
    private async Task<bool> PrepareServerQuoteOpenAsync(QuoteRecord quote)
    {
        if (!quote.RowsLoaded && !await LoadSelectedDetailAsync(quote)) return false;
        if (string.IsNullOrEmpty(quote.ProjectId) || Application.Current?.MainWindow is not MainWindow main) return true;
        var answer = MessageBox.Show(L("Pakkumisega on seotud ühine töö serveris. Kas avad terve töö (nesting ja kõik partiid)?\n\nEi = laadi ainult pakkumise read.",
                "The quote is linked to a shared job on the server. Open the whole job (nesting and all batches)?\n\nNo = load only the quote rows."),
            "Pakkumine", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.No) return true;
        return !await main.OpenSharedJobByIdAsync(quote.ProjectId);   // ei avanenud (teade näidatud) → pakkumise read
    }
}
