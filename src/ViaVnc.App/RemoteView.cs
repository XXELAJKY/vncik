using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ViaVnc.Core;

namespace ViaVnc.App;

/// <summary>Zobrazuje vzdialenú plochu a posiela na ňu myš a klávesnicu.</summary>
internal sealed class RemoteView : Control
{
    private readonly RfbClient _client;
    private readonly bool _viewOnly;
    private readonly Dictionary<PhysicalKey, uint> _pressed = [];
    private WriteableBitmap? _bitmap;
    private int _pending;
    private byte _buttons;
    private bool _actualSize;

    public RemoteView(RfbClient client, bool viewOnly)
    {
        _client = client;
        _viewOnly = viewOnly;
        Focusable = true;
        ClipToBounds = true;
        client.Updated += () =>
        {
            if (Interlocked.Exchange(ref _pending, 1) == 0) Dispatcher.UIThread.Post(Refresh, DispatcherPriority.Render);
        };
    }

    public bool ActualSize
    {
        get => _actualSize;
        set { _actualSize = value; InvalidateMeasure(); InvalidateVisual(); }
    }

    protected override Size MeasureOverride(Size available) =>
        _actualSize ? new Size(_client.Width, _client.Height) : default;

    private unsafe void Refresh()
    {
        Interlocked.Exchange(ref _pending, 0);
        lock (_client.Sync)
        {
            int w = _client.Width, h = _client.Height;
            if (_bitmap is null || _bitmap.PixelSize.Width != w || _bitmap.PixelSize.Height != h)
            {
                _bitmap?.Dispose();
                _bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                InvalidateMeasure();
            }
            using var frame = _bitmap.Lock();
            fixed (uint* source = _client.Pixels)
                for (var row = 0; row < h; row++)
                    Buffer.MemoryCopy(source + row * w, (byte*)frame.Address + row * frame.RowBytes, frame.RowBytes, w * 4);
        }
        InvalidateVisual();
    }

    private Rect Target()
    {
        double w = _client.Width, h = _client.Height;
        var scale = _actualSize ? 1 : Math.Min(Bounds.Width / w, Bounds.Height / h);
        var size = new Size(w * scale, h * scale);
        return new Rect(new Point(Math.Max(0, (Bounds.Width - size.Width) / 2), Math.Max(0, (Bounds.Height - size.Height) / 2)), size);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brush.Parse("#14202E"), new Rect(Bounds.Size));
        if (_bitmap is not null) context.DrawImage(_bitmap, Target());
    }

    private void Pointer(PointerEventArgs e, byte extra = 0)
    {
        if (_viewOnly) return;
        var p = e.GetCurrentPoint(this);
        var target = Target();
        if (target.Width <= 0) return;
        _buttons = (byte)((p.Properties.IsLeftButtonPressed ? 1 : 0) | (p.Properties.IsMiddleButtonPressed ? 2 : 0) |
                          (p.Properties.IsRightButtonPressed ? 4 : 0));
        var x = (int)((p.Position.X - target.X) * _client.Width / target.Width);
        var y = (int)((p.Position.Y - target.Y) * _client.Height / target.Height);
        Send(_client.SendPointerAsync(x, y, (byte)(_buttons | extra)));
        if (extra != 0) Send(_client.SendPointerAsync(x, y, _buttons));
    }

    protected override void OnPointerMoved(PointerEventArgs e) => Pointer(e);
    protected override void OnPointerPressed(PointerPressedEventArgs e) { Focus(); Pointer(e); e.Handled = true; }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) => Pointer(e);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (e.Delta.Y != 0) Pointer(e, e.Delta.Y > 0 ? (byte)8 : (byte)16);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_viewOnly) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var meta = e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var keysym = Keys.Special(e.Key);
        // Skratky (Ctrl+C, Alt+F…). Ctrl+Alt je na Windows aj AltGr, ten rieši OnTextInput.
        if (keysym == 0 && (meta || ctrl != alt)) keysym = Keys.Plain(e.Key);
        if (keysym == 0) return; // bežný znak príde cez OnTextInput
        _pressed[e.PhysicalKey] = keysym;
        Send(_client.SendKeyAsync(keysym, true));
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (_pressed.Remove(e.PhysicalKey, out var keysym)) Send(_client.SendKeyAsync(keysym, false));
        e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (_viewOnly || string.IsNullOrEmpty(e.Text)) return;
        // AltGr drží Ctrl+Alt; pred znakom sa uvoľnia, inak by vznikla skratka.
        var modifiers = _pressed.Where(p => p.Value is 0xFFE3 or 0xFFE4 or 0xFFE9 or 0xFFEA or 0xFE03).ToList();
        foreach (var m in modifiers) Send(_client.SendKeyAsync(m.Value, false));
        foreach (var rune in e.Text.EnumerateRunes())
        {
            var keysym = Keys.FromChar(rune.Value);
            if (keysym == 0) continue;
            Send(_client.SendKeyAsync(keysym, true));
            Send(_client.SendKeyAsync(keysym, false));
        }
        foreach (var m in modifiers) Send(_client.SendKeyAsync(m.Value, true));
        e.Handled = true;
    }

    protected override void OnLostFocus(Avalonia.Input.FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        ReleaseKeys();
    }

    public void ReleaseKeys()
    {
        foreach (var keysym in _pressed.Values) Send(_client.SendKeyAsync(keysym, false));
        _pressed.Clear();
    }

    public void SendCtrlAltDel()
    {
        if (_viewOnly) return;
        uint[] keys = [0xFFE3, 0xFFE9, 0xFFFF];
        foreach (var k in keys) Send(_client.SendKeyAsync(k, true));
        foreach (var k in keys.Reverse()) Send(_client.SendKeyAsync(k, false));
        Focus();
    }

    // Chybu spojenia ohlási prijímacia slučka; tu ju stačí zachytiť.
    private static async void Send(Task task)
    {
        try { await task; }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }
}

internal static class Keys
{
    public static uint Special(Key key) => key switch
    {
        Key.Back => 0xFF08, Key.Tab => 0xFF09, Key.Enter => 0xFF0D, Key.Escape => 0xFF1B, Key.Delete => 0xFFFF,
        Key.Home => 0xFF50, Key.Left => 0xFF51, Key.Up => 0xFF52, Key.Right => 0xFF53, Key.Down => 0xFF54,
        Key.PageUp => 0xFF55, Key.PageDown => 0xFF56, Key.End => 0xFF57, Key.Insert => 0xFF63,
        Key.PrintScreen => 0xFF61, Key.Pause => 0xFF13, Key.Apps => 0xFF67,
        Key.CapsLock => 0xFFE5, Key.NumLock => 0xFF7F, Key.Scroll => 0xFF14,
        >= Key.F1 and <= Key.F12 => 0xFFBE + (uint)(key - Key.F1),
        Key.LeftShift => 0xFFE1, Key.RightShift => 0xFFE2,
        Key.LeftCtrl => 0xFFE3, Key.RightCtrl => 0xFFE4,
        Key.LeftAlt => 0xFFE9, Key.RightAlt => 0xFFEA,
        // Cmd na Macu sa správa ako Ctrl, aby fungovalo kopírovanie a vkladanie.
        Key.LWin => OperatingSystem.IsMacOS() ? 0xFFE3u : 0xFFEBu,
        Key.RWin => OperatingSystem.IsMacOS() ? 0xFFE4u : 0xFFECu,
        _ => 0,
    };

    public static uint Plain(Key key) => key switch
    {
        >= Key.A and <= Key.Z => (uint)('a' + (key - Key.A)),
        >= Key.D0 and <= Key.D9 => (uint)('0' + (key - Key.D0)),
        Key.Space => ' ',
        _ => 0,
    };

    public static uint FromChar(int c) =>
        c is >= 0x20 and <= 0x7E or >= 0xA0 and <= 0xFF ? (uint)c : c > 0xFF ? 0x01000000u + (uint)c : 0;
}
