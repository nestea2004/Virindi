using AcClient.Core.Crypto;

namespace AcClient.Core.Net;

/// <summary>
/// Checks the server's encrypted checksums. The server spends one key per new packet, but packets
/// can be late or lost, so any unused key in a window round the newest one used is accepted, once.
/// The window follows the newest key, so lost packets don't use it up.
/// </summary>
internal sealed class InboundKeys(uint seed)
{
    /// <summary>How many packets in a row may go missing before the next can't be recognised.</summary>
    public const int Ahead = 256;
    /// <summary>How many unused keys of missing packets are remembered.</summary>
    public const int Behind = 1024;

    private readonly Isaac _stream = new(seed);
    private readonly List<uint> _unused = new(); // in stream order
    private int _newest;                         // where in _unused the keys after the newest used one start

    /// <summary>Uses up a key; false when it isn't one the server could have used now.</summary>
    public bool Use(uint key)
    {
        while (_unused.Count - _newest < Ahead) _unused.Add(_stream.Next());
        int at = _unused.IndexOf(key);
        if (at < 0) return false;
        _unused.RemoveAt(at);
        _newest = at >= _newest ? at : _newest - 1;
        if (_newest > Behind)
        {
            _unused.RemoveRange(0, _newest - Behind);
            _newest = Behind;
        }
        return true;
    }
}
