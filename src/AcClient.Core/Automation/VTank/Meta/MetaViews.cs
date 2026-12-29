using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace AcClient.Core.Automation.VTank.Meta;

public enum MetaControlKind { Label, Button }

/// <summary>One control in a window a meta made. The label, text and visibility can change; the rest is as the meta wrote it.</summary>
public sealed class MetaViewControl
{
    public required MetaControlKind Kind { get; init; }
    public required string Name { get; init; }
    public float Left { get; init; }
    public float Top { get; init; }
    public float Width { get; init; }
    public float Height { get; init; }
    /// <summary>An expression to run when it is pressed; "" for none.</summary>
    public string Expression { get; init; } = "";
    /// <summary>The state to go to when it is pressed; "" for none.</summary>
    public string State { get; init; } = "";
    public string Text { get; internal set; } = "";
    public bool Visible { get; internal set; } = true;
}

/// <summary>A window a meta made (Create View): a title, a size and its controls.</summary>
public sealed class MetaView
{
    public required string Name { get; init; }
    public required string Title { get; init; }
    public float Width { get; init; }
    public float Height { get; init; }
    public IReadOnlyList<MetaViewControl> Controls { get; init; } = [];
    /// <summary>Whether it is on screen: the player can close it, and open it again from the Meta page.</summary>
    public bool Visible { get; internal set; } = true;

    public MetaViewControl? Find(string name) => Controls.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Reads VirindiTank's view XML: a view with a width, a height and a title around a "layout" control
    /// that holds buttons and labels placed by left, top, width and height.
    /// Kinds this doesn't know are listed in <paramref name="skipped"/>. Throws <see cref="FormatException"/> on bad XML.
    /// </summary>
    public static MetaView Parse(string name, string xml, List<string>? skipped = null)
    {
        XElement root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml.Trim('\uFEFF', ' ', '\r', '\n', '\t', '\0')),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            root = XElement.Load(reader);
        }
        catch (XmlException e) { throw new FormatException(e.Message); }
        var controls = new List<MetaViewControl>();
        Read(root, 0, 0, 0);

        float width = Number(root, "width", 0), height = Number(root, "height", 0);
        return new MetaView
        {
            Name = name,
            Title = Attr(root, "title") is { Length: > 0 } title ? title : name,
            // At least large enough for what is in it, so nothing is cut off.
            Width = Math.Clamp(Math.Max(width, controls.Select(c => c.Left + c.Width).DefaultIfEmpty(60).Max()), 40, 2000),
            Height = Math.Clamp(Math.Max(height, controls.Select(c => c.Top + c.Height).DefaultIfEmpty(20).Max()), 16, 2000),
            Controls = controls,
        };

        void Read(XElement parent, float x, float y, int depth)
        {
            if (depth > 16) return;
            foreach (var e in parent.Elements())
            {
                string type = (Attr(e, "type") is { Length: > 0 } t ? t : Attr(e, "progid")).ToLowerInvariant();
                float left = x + Number(e, "left", 0), top = y + Number(e, "top", 0);
                MetaControlKind? kind = type.Contains("button") ? MetaControlKind.Button
                    : type.Contains("static") || type.Contains("label") || type == "text" ? MetaControlKind.Label
                    : null;
                if (kind is { } k)
                    controls.Add(new MetaViewControl
                    {
                        Kind = k, Name = Attr(e, "name"), Left = left, Top = top,
                        Width = Math.Max(4, Number(e, "width", 75)), Height = Math.Max(8, Number(e, "height", 20)),
                        Text = Attr(e, "text"), Expression = Attr(e, "actionexpr"), State = Attr(e, "setstate"),
                    });
                else if (!type.Contains("layout") && type.Length > 0 && skipped?.Contains(type) == false) skipped.Add(type);
                if (kind is null) Read(e, left, top, depth + 1);
            }
        }
    }

    private static string Attr(XElement e, string name) =>
        e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";

    private static float Number(XElement e, string name, float fallback) =>
        float.TryParse(Attr(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? Math.Clamp(v, -4000, 4000) : fallback;
}

/// <summary>The windows the running meta has made, by name; the client draws them, expressions change them.</summary>
public sealed class MetaViews
{
    private readonly Dictionary<string, MetaView> _views = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<MetaView> All => _views.Values;
    public int Count => _views.Count;
    public MetaView? Find(string name) => _views.GetValueOrDefault(name);

    /// <summary>Windows were made, closed or taken away, or a control changed.</summary>
    public event Action? Changed;

    /// <summary>Adds a window, or replaces the one of that name.</summary>
    public void Set(MetaView view) { _views[view.Name] = view; Changed?.Invoke(); }

    public bool Remove(string name)
    {
        if (!_views.Remove(name)) return false;
        Changed?.Invoke();
        return true;
    }

    public void Clear()
    {
        if (_views.Count == 0) return;
        _views.Clear();
        Changed?.Invoke();
    }

    public void Show(MetaView view, bool visible)
    {
        if (view.Visible == visible) return;
        view.Visible = visible;
        Changed?.Invoke();
    }

    public void SetText(MetaViewControl control, string text)
    {
        if (control.Text == text) return;
        control.Text = text;
        Changed?.Invoke();
    }

    public void SetVisible(MetaViewControl control, bool visible)
    {
        if (control.Visible == visible) return;
        control.Visible = visible;
        Changed?.Invoke();
    }
}
