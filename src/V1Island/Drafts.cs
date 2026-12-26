using Microsoft.Data.Sqlite;

namespace V1Island;

internal sealed partial class IslandWindow
{
    private const string DraftWarning = "Текст пока только в памяти. Не выходите из приложения. Повтор записи через 5 с.";
    private readonly Dictionary<long, string> pendingNotes = [];
    private List<string>? pendingDocuments;
    private long retryDraftsAt;
    private bool HasDrafts => pendingNotes.Count != 0 || pendingDocuments != null;

    private bool TryWrite(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            if (!stopping) Feedback("Запись не удалась. Проверьте свободное место и доступ к базе.");
            return false;
        }
    }

    private void SaveNoteDraft(long id, string text)
    {
        pendingNotes[id] = text;
        if (TryWrite(() => store.SaveNote(id, text))) pendingNotes.Remove(id);
        UpdateDraftStatus();
    }

    private void SaveDocuments(List<string> documents)
    {
        pendingDocuments = TryWrite(() => store.Write("writer-docs", documents)) ? null : documents;
        UpdateDraftStatus();
    }

    private void RetryDrafts()
    {
        foreach (var (id, text) in pendingNotes.ToArray()) SaveNoteDraft(id, text);
        if (pendingDocuments != null) SaveDocuments(pendingDocuments);
    }

    private void UpdateDraftStatus()
    {
        if (stopping) return;
        if (HasDrafts)
        {
            if (Environment.TickCount64 >= retryDraftsAt) retryDraftsAt = Environment.TickCount64 + 5000;
            Feedback(DraftWarning);
        }
        else if (noticeFeedback == DraftWarning) Feedback("Текст сохранён");
    }
}
