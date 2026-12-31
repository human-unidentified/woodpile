using Avalonia;
using Avalonia.Controls;
using Woodpile.App.ViewModels;

namespace Woodpile.App.Views;

/// <summary>A text box for a branch or tag name, checked against local names and git while the user types.</summary>
public sealed class RefNameField : TextBox
{
    private readonly IReadOnlySet<string> _existingNames;
    private readonly Func<string, CancellationToken, Task<bool>>? _validateName;
    private readonly bool _allowExisting;
    private readonly string _emptyMessage;
    private readonly string _invalidMessage;
    private readonly Func<string, string> _existingMessage;
    private readonly NameValidationState _validation;
    private CancellationTokenSource? _pending;
    private string? _error;
    private bool _edited;
    private bool _existing;
    private readonly bool _ready;

    public RefNameField(
        IReadOnlyCollection<string>? existingNames = null,
        Func<string, CancellationToken, Task<bool>>? validateName = null,
        bool allowExisting = false,
        string? text = null,
        string emptyMessage = "Enter a branch name.",
        string invalidMessage = "Branch name is not valid.",
        Func<string, string>? existingMessage = null,
        Action<bool>? acceptChanged = null)
    {
        _existingNames = (existingNames ?? []).ToHashSet(StringComparer.Ordinal);
        _validateName = validateName;
        _allowExisting = allowExisting;
        _emptyMessage = emptyMessage;
        _invalidMessage = invalidMessage;
        _existingMessage = existingMessage ?? (name => $"Branch \"{name}\" already exists.");
        _validation = new NameValidationState(enabled => acceptChanged?.Invoke(enabled));
        if (text is not null)
        {
            Text = text;
        }

        _ready = true;
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (!_ready || change.Property != TextProperty)
        {
            return;
        }

        if (!_edited)
        {
            // A name checked before the first edit must not show an error on that edit.
            _edited = true;
            _error = null;
        }

        _ = ValidateAsync();
    }

    /// <summary>The last validation error, also before the first edit.</summary>
    public string? Error => _error;

    /// <summary>The error to show, which is null before the first edit of the field.</summary>
    public string? VisibleError => _edited ? _error : null;

    /// <summary>True while the last completed check accepted the name. It stays true while a new check runs.</summary>
    public bool IsValid => _validation.IsValid;

    /// <summary>True when the name is valid and no check is running.</summary>
    public bool CanAccept => _validation.CanAccept;

    /// <summary>True when the name is one of the existing names.</summary>
    public bool IsExisting => _existing;

    public string TrimmedName => Text?.Trim() ?? string.Empty;

    /// <summary>Raised when the text or the validation state changes an error or the existing flag.</summary>
    public event Action? Changed;

    /// <summary>Validates the text that the field opened with. The error stays hidden until the first edit.</summary>
    public Task ValidateInitialAsync() => ValidateAsync();

    public void CancelPending()
    {
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
    }

    private void Apply(string? error, bool existing)
    {
        _error = error;
        _existing = existing;
        _validation.SetResult(error is null);
        Changed?.Invoke();
    }

    private async Task ValidateAsync()
    {
        CancelPending();
        var name = TrimmedName;
        if (name.Length == 0)
        {
            Apply(_emptyMessage, existing: false);
            return;
        }

        if (_existingNames.Contains(name))
        {
            Apply(_allowExisting ? null : _existingMessage(name), existing: true);
            return;
        }

        if (_validateName is null)
        {
            Apply(null, existing: false);
            return;
        }

        var cts = new CancellationTokenSource();
        _pending = cts;
        _validation.BeginCheck();
        _existing = false;
        Changed?.Invoke();
        try
        {
            var valid = await _validateName(name, cts.Token);
            if (cts.IsCancellationRequested || !string.Equals(name, TrimmedName, StringComparison.Ordinal))
            {
                return;
            }

            Apply(valid ? null : _invalidMessage, existing: false);
        }
        catch (OperationCanceledException)
        {
            if (!cts.IsCancellationRequested)
            {
                Apply(_invalidMessage, existing: false);
            }
        }
        catch (Exception)
        {
            if (!cts.IsCancellationRequested)
            {
                Apply(_invalidMessage, existing: false);
            }
        }
        finally
        {
            if (ReferenceEquals(_pending, cts))
            {
                _pending = null;
                cts.Dispose();
            }
        }
    }
}
