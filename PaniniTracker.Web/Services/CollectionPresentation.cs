using PaniniTracker.Core.Models;

namespace PaniniTracker.Web.Services;

public record CollectionHint(string Icon, string Title, string Description)
{
    public static CollectionHint For(string tab, bool filtered, CollectionSummary basic, CollectionSummary? extras)
    {
        if (filtered)
            return new("search", "Δεν βρέθηκαν αποτελέσματα", "Δοκίμασε διαφορετική αναζήτηση ή καθάρισε τα φίλτρα.");

        bool complete = basic.Total > 0 && basic.Owned == basic.Total;
        bool extraComplete = extras is { Total: > 0 } && extras.Total == extras.Owned;
        if (tab is "missing" or "extras" && complete && extraComplete)
            return new("owned", "Ολοκλήρωσες ολόκληρη τη συλλογή!", "Έχεις όλα τα βασικά και όλα τα Extra αυτοκόλλητα.");

        return tab switch
        {
            "missing" when complete => new("owned", "Ολοκλήρωσες τη βασική συλλογή σου!", "Δεν σου λείπει κανένα βασικό αυτοκόλλητο."),
            "extras" when extraComplete => new("owned", "Ολοκλήρωσες τα Extra αυτοκόλλητα!", "Δεν σου λείπει κανένα Extra."),
            "duplicates" => new("duplicates", "Δεν έχεις διαθέσιμα διπλά", "Τα επιπλέον αντίτυπα θα εμφανίζονται εδώ."),
            "owned" when basic.Total + (extras?.Total ?? 0) > 0 => new("bolt", "Ξεκίνα τη συλλογή σου", "Καταχώρισε τα πρώτα σου αυτοκόλλητα."),
            _ => new("total", "Δεν υπάρχουν διαθέσιμα αυτοκόλλητα", "Έλεγξε τη λίστα του άλμπουμ στη Διαχείριση.")
        };
    }

    public static (string Kind, string Text) Entry(AddStickerResult result) =>
        (result.Unknown > 0 ? "warning" : result.Added + result.Duplicates > 0 ? "success" : "info",
         $"Νέα αυτοκόλλητα: {result.Added} · Διπλά: {result.Duplicates} · Μη αναγνωρισμένοι κωδικοί: {result.Unknown}");
}

public sealed record QuickAttempt(string Text, bool Adding)
{
    public bool Saved { get; set; }
}

public sealed class QuickGuard
{
    private (string Text, bool Adding, long At)? last;
    public bool Busy { get; private set; }

    public void Edited() => last = null;

    public async Task SubmitAsync(string text, bool adding, Func<QuickAttempt, Task> submit, long now)
    {
        if (Busy || last is { } previous && previous.Adding == adding &&
            previous.Text == text && now - previous.At < 400) return;

        Busy = true;
        last = null;
        try
        {
            var attempt = new QuickAttempt(text, adding);
            await submit(attempt);
            if (attempt.Saved) last = (text, adding, now);
        }
        finally { Busy = false; }
    }
}
