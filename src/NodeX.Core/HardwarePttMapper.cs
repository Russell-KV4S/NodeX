namespace NodeX.Core;

/// <summary>
/// Maps one physical phone button (a volume key, a headset button...) to push-to-talk. A platform head feeds every
/// key event to <see cref="OnKey"/>; the mapped key is consumed and reported through <see cref="Pressed"/>, and
/// "learn" mode captures whichever key the user presses next so they can pick the button themselves.
/// Key codes are whatever the platform uses (Android <c>KeyEvent</c> codes); 0 means "none".
/// </summary>
public sealed class HardwarePttMapper
{
    // Android codes that must never be captured or consumed: Home, Back, Power, App switch, Menu.
    private static readonly HashSet<int> Reserved = [3, 4, 26, 82, 187];

    /// <summary>
    /// Desktop key codes are this plus the Avalonia <c>Key</c> value, so they can never equal an Android code
    /// (Android codes are all below 1000) or its reserved list.
    /// </summary>
    public const int DesktopKeyBase = 0x10000;

    /// <summary>
    /// Checks a key number typed in by hand (Android <c>KeyEvent</c> code, as tools like Button Mapper show it, e.g.
    /// "58" for ALT_RIGHT). Returns null and the code when usable, or a message saying why not. For phones whose
    /// button is awkward to press during "Choose button" (field request, 2026-12-07: a MAXo phone's PTT key).
    /// </summary>
    public static string? ParseManualAndroidKey(string? text, out int code)
    {
        code = 0;
        string t = (text ?? "").Trim();
        if (t.Length == 0) return "Type the button's key number.";
        if (!int.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n)
            || n < 1 || n > 999)
            return "Use a whole number from 1 to 999.";
        if (Reserved.Contains(n)) return "That key (Home, Back, Power, Menu or App switch) can't be used.";
        code = n;
        return null;
    }

    private readonly Lock _gate = new();
    private int _mapped;
    private bool _learning;
    private int _swallowUpFor;
    private bool _isDown;

    /// <summary>The key that acts as PTT; 0 = none.</summary>
    public int MappedKey
    {
        get { lock (_gate) return _mapped; }
        set
        {
            bool release;
            lock (_gate)
            {
                if (Reserved.Contains(value)) value = 0;
                if (_mapped == value) return;
                release = _isDown;
                _mapped = value;
                _isDown = false;
            }
            if (release) Pressed?.Invoke(false);   // never leave a key "held" when the mapping changes
        }
    }

    public bool IsLearning
    {
        get { lock (_gate) return _learning; }
    }

    /// <summary>Raised with true when the mapped key goes down and false when it comes up (not for auto-repeat).</summary>
    public event Action<bool>? Pressed;

    /// <summary>Raised when learn mode captured a key.</summary>
    public event Action<int>? KeyLearned;

    /// <summary>Raised when learn mode starts or ends without a key (cancelled).</summary>
    public event Action? LearningChanged;

    /// <summary>
    /// Reports a release if the mapped key is currently held. Call when the window loses focus: the real key-up goes
    /// to another window, and the transmitter must not stay keyed.
    /// </summary>
    public void ReleaseHeld()
    {
        bool release;
        lock (_gate) { release = _isDown; _isDown = false; }
        if (release) Pressed?.Invoke(false);
    }

    /// <summary>The next ordinary key press is captured instead of being delivered.</summary>
    public void BeginLearn()
    {
        lock (_gate) { _learning = true; _swallowUpFor = 0; }
        LearningChanged?.Invoke();
    }

    public void CancelLearn()
    {
        bool was;
        lock (_gate) { was = _learning; _learning = false; }
        if (was) LearningChanged?.Invoke();
    }

    /// <summary>
    /// Offers a key event to the mapper. Returns true when it was consumed (the caller must not pass it on).
    /// </summary>
    /// <param name="isRepeat">True for auto-repeat while the key is held.</param>
    public bool OnKey(int keyCode, bool down, bool isRepeat)
    {
        if (Reserved.Contains(keyCode)) return false;

        bool learned = false;
        bool? press = null;
        bool consume;

        lock (_gate)
        {
            if (_learning && down && !isRepeat)
            {
                _learning = false;
                _swallowUpFor = keyCode;
                learned = true;
                consume = true;
            }
            else if (!down && keyCode == _swallowUpFor && _swallowUpFor != 0 && !(_isDown && keyCode == _mapped))
            {
                // The release of the key we just learned. Never this branch while that key is keying PTT: a stale
                // swallow (its release was missed during Learn) must not eat a PTT release and leave TX on air.
                _swallowUpFor = 0;
                consume = true;
            }
            else if (_mapped != 0 && keyCode == _mapped)
            {
                consume = true;
                if (down && keyCode == _swallowUpFor) _swallowUpFor = 0;   // the learned release was missed
                if (!isRepeat)
                {
                    if (down && !_isDown) { _isDown = true; press = true; }
                    else if (!down && _isDown) { _isDown = false; press = false; }
                }
            }
            else
            {
                consume = false;
            }
        }

        if (learned)
        {
            KeyLearned?.Invoke(keyCode);
            LearningChanged?.Invoke();
        }
        if (press is { } p) Pressed?.Invoke(p);
        return consume;
    }
}
