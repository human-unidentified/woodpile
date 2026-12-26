using Woodpile.Platform.Storage;

namespace Woodpile.App.ViewModels;

/// <summary>
/// The unsaved text of the commit box of one tab. Text typed for Amend is a separate draft,
/// so a normal commit never starts with it.
/// </summary>
internal sealed class CommitDraftKeeper
{
    private readonly IUiTimer _timer;
    private readonly Func<string?> _autoFilled;
    private readonly Func<string, bool> _isHeadMessage;
    private string _text = string.Empty;
    private bool _textIsForAmend;
    private string? _amendHead;
    private bool _amendEntered;

    // The box text from before Amend showed its draft in place of it.
    private string? _replacedText;

    public CommitDraftKeeper(IUiDispatcher ui, Func<string?> autoFilled, Func<string, bool> isHeadMessage)
    {
        _autoFilled = autoFilled;
        _isHeadMessage = isHeadMessage;
        _timer = ui.CreateTimer(TimeSpan.FromSeconds(2), Save);
    }

    public string? CommitDraft { get; set; }

    public Settings.AmendDraftSettings? AmendDraft { get; set; }

    /// <summary>The draft to store, or null to remove it.</summary>
    public event Action<string?>? CommitDraftChanged;

    /// <summary>The draft to store, or null to remove it.</summary>
    public event Action<Settings.AmendDraftSettings?>? AmendDraftChanged;

    /// <summary>An Amend draft that the box will not show again.</summary>
    public event Action<string>? AmendDraftDropped;

    public void Edit(string text, bool amend)
    {
        _text = text;
        _textIsForAmend = amend;
        _timer.Stop();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public void Flush()
    {
        if (_timer.IsEnabled)
        {
            Save();
        }
    }

    /// <summary>Returns the text for the box when Amend replaces the commit <paramref name="head"/>.</summary>
    public string EnterAmend(string? head, string shown)
    {
        _amendHead = head;
        if (_amendEntered)
        {
            // A refused amend reloads: the box still shows the draft, now for the new HEAD.
            if (AmendDraft is { } current && current.Head != head && current.Text == shown)
            {
                current.Head = head;
                SetAmendDraft(current);
            }

            return shown;
        }

        _amendEntered = true;
        if (AmendDraft is not { } draft)
        {
            return shown;
        }

        var empty = string.IsNullOrWhiteSpace(shown);
        if (draft.Head == head && (empty || (shown == CommitDraft && !draft.Superseded)))
        {
            _replacedText = shown;
            return draft.Text;
        }

        if (draft.Head != head || shown != draft.Text)
        {
            Drop(draft.Text);
        }

        return shown;
    }

    /// <summary>Returns the text for the box after Amend was turned off.</summary>
    public string LeaveAmend(string shown)
    {
        var restore = _replacedText is not null && shown == (AmendDraft?.Text ?? string.Empty);
        var text = restore ? _replacedText! : shown;
        _replacedText = null;
        _amendEntered = false;
        return text;
    }

    /// <summary>Forgets the committed text and returns the text for the empty box.</summary>
    public string Committed(string message, bool amend)
    {
        _timer.Stop();
        CommitDraft = amend ? _replacedText : null;
        _replacedText = null;
        _amendEntered = false;
        CommitDraftChanged?.Invoke(CommitDraft);
        if (!amend && AmendDraft is { } obsolete && obsolete.Text != message)
        {
            Drop(obsolete.Text);
        }
        else
        {
            SetAmendDraft(null);
        }

        return CommitDraft ?? string.Empty;
    }

    private void Drop(string text)
    {
        AmendDraftDropped?.Invoke(text);
        SetAmendDraft(null);
    }

    private void SetAmendDraft(Settings.AmendDraftSettings? draft)
    {
        AmendDraft = draft;
        AmendDraftChanged?.Invoke(draft);
    }

    private void Save()
    {
        _timer.Stop();
        if (_text == _autoFilled())
        {
            return;
        }

        var text = string.IsNullOrWhiteSpace(_text) ? null : _text;
        if (_textIsForAmend)
        {
            SetAmendDraft(text is null || _isHeadMessage(text) ? null : new() { Text = text, Head = _amendHead });
            return;
        }

        if (text != CommitDraft && AmendDraft is { Superseded: false } older)
        {
            older.Superseded = true;
            SetAmendDraft(older);
        }

        CommitDraft = text;
        CommitDraftChanged?.Invoke(text);
    }
}
