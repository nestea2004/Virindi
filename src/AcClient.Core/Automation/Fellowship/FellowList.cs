namespace AcClient.Core.Automation.FellowCommands;

/// <summary>
/// LifeTank's Auto-Fellow waiting list (clsFellowList): players who asked to join a full
/// fellowship wait in line; when a spot opens the first in line is told and has 2 minutes to
/// ask again (5 after a crash). When a fellow leaves, the fellowship is asked whether it was a
/// crash ("!crash" within 30 seconds keeps the spot for them).
/// </summary>
public sealed class FellowList
{
    /// <summary>MAX_FELLOW.</summary>
    public const int MaxFellows = 9;
    public static readonly TimeSpan CrashWait = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan TurnTime = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan CrashTurnTime = TimeSpan.FromMinutes(5);

    private enum Phase { None, CrashTest, CrashFound, RecruitTop }

    private readonly List<string> _names = new();
    private readonly Action<string, string> _tell;
    private readonly Action<string> _fellowSay;
    private readonly Action<string> _log;
    private Phase _phase;
    private DateTime? _deadline;
    private string _crashedName = "";

    /// <param name="tell">Sends a tell (name, text).</param>
    /// <param name="fellowSay">Says something on the fellowship channel.</param>
    /// <param name="log">A line for the macro log.</param>
    public FellowList(Action<string, string> tell, Action<string> fellowSay, Action<string> log)
    {
        _tell = tell;
        _fellowSay = fellowSay;
        _log = log;
    }

    public IReadOnlyList<string> Names => _names;
    public int Count => _names.Count;

    /// <summary>The list changed (for the page).</summary>
    public event Action? Changed;

    /// <summary>True while waiting for a "!crash" after a fellow left (crashState).</summary>
    public bool WaitingForCrash => _phase == Phase.CrashTest;

    /// <summary>1-based place in line, 0 when not on the list (checkPosition).</summary>
    public int PositionOf(string name) => _names.FindIndex(n => Same(n, name)) + 1;
    public bool IsOnList(string name) => PositionOf(name) > 0;
    /// <summary>checkYourTurn: first in line.</summary>
    public bool IsTurnOf(string name) => _names.Count > 0 && Same(_names[0], name);

    /// <summary>getListString.</summary>
    public string Describe() => _names.Count == 0 ? "my Auto-List is empty" : string.Join(", ", _names);

    /// <summary>addToLine: false when already on the list.</summary>
    public bool Add(string name, bool atTop = false)
    {
        name = name.Trim();
        if (name == "") return false;
        if (IsOnList(name)) { _log(name + " is already on the list."); return false; }
        if (atTop) _names.Insert(0, name); else _names.Add(name);
        _log(name + " was added to the list.");
        _tell(name, $"You have been added to list (# {PositionOf(name)} of {_names.Count})");
        Changed?.Invoke();
        return true;
    }

    /// <summary>removeFromLine.</summary>
    public bool Remove(string name, bool tell = true)
    {
        int i = PositionOf(name) - 1;
        if (i < 0) { _log(name + " was not found on the list."); return false; }
        string who = _names[i];
        _names.RemoveAt(i);
        _log(who + " was removed from the list.");
        if (tell) _tell(who, "You have been removed from the list");
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        _names.Clear();
        _phase = Phase.None;
        _deadline = null;
        Changed?.Invoke();
    }

    /// <summary>moveUp / moveDown (0-based index).</summary>
    public void Move(int index, int by)
    {
        int to = index + by;
        if (index < 0 || index >= _names.Count || to < 0 || to >= _names.Count) return;
        (_names[index], _names[to]) = (_names[to], _names[index]);
        Changed?.Invoke();
    }

    /// <summary>startCrashTest: a fellow left while people wait.</summary>
    public void StartCrashTest(string name, DateTime now)
    {
        _crashedName = name;
        _fellowSay($"{name} left fellow. If a crash or relog, send:  !crash  :to fellow in next 30 seconds");
        _phase = Phase.CrashTest;
        _deadline = now + CrashWait;
    }

    /// <summary>foundCrash: someone said "!crash" in time: the one who left goes to the top of the list.</summary>
    public void FoundCrash()
    {
        if (_crashedName != "")
        {
            _fellowSay($"Adding {_crashedName} to top of list. They have 5 mins to reconnect");
            Add(_crashedName, atTop: true);
            _crashedName = "";
        }
        _phase = Phase.CrashFound;
    }

    /// <summary>notifyNext: tells the first in line their spot is open.</summary>
    public void NotifyNext(DateTime now)
    {
        if (_names.Count == 0) return;
        bool crash = _phase == Phase.CrashFound;
        _tell(_names[0], $"Your spot in the fellow is open. You have {(crash ? 5 : 2)} mins to join fellow");
        _deadline = now + (crash ? CrashTurnTime : TurnTime);
        _phase = Phase.RecruitTop;
    }

    /// <summary>removeNext: the first in line let their time run out.</summary>
    public void RemoveNext(DateTime now)
    {
        if (_names.Count == 0) return;
        string name = _names[0];
        _tell(name, "Sorry, your 2 mins is up, removing you from the list");
        _deadline = null;
        _names.RemoveAt(0);
        _log("Removing " + name + " from the list");
        Changed?.Invoke();
        NotifyNext(now);
    }

    /// <summary>The list's timer (m_tmrListCheck_OnTimeout); <paramref name="fellows"/> is the fellowship's size.</summary>
    public void Update(DateTime now, int fellows)
    {
        if (_deadline is not { } due || now < due) return;
        _deadline = null;
        switch (_phase)
        {
            case Phase.CrashTest:
                _fellowSay("No !crash message, so recruiting next person in line");
                _crashedName = "";
                NotifyNext(now);
                break;
            case Phase.CrashFound:
                NotifyNext(now);
                break;
            case Phase.RecruitTop:
                if (fellows < MaxFellows) RemoveNext(now);
                break;
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
