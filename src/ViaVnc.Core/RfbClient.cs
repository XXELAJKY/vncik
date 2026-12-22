using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace ViaVnc.Core;

public sealed class VncAuthException(string message) : IOException(message);

/// <summary>
/// Klient protokolu VNC (RFB, RFC 6143): prihlásenie bez hesla alebo VNC heslom,
/// kódovania ZRLE, CopyRect a Raw. Všetko od servera sa overuje ako nedôveryhodný vstup.
/// Spojenie nie je šifrované.
/// </summary>
public sealed class RfbClient : IDisposable
{
    private const int MaxSide = 16384;
    private const long MaxPixels = 64L * 1024 * 1024;

    private readonly Stream _stream;
    private readonly IDisposable? _owner;
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly ChunkStream _compressed = new();
    private ZLibStream? _zlib;

    private RfbClient(Stream stream, IDisposable? owner)
    {
        _stream = stream;
        _owner = owner;
    }

    public int Width { get; private set; }
    public int Height { get; private set; }
    public string DesktopName { get; private set; } = "";

    /// <summary>Obraz vo formáte BGRA. Číta sa a mení iba pod zámkom <see cref="Sync"/>.</summary>
    public uint[] Pixels { get; private set; } = [];
    public object Sync { get; } = new();

    /// <summary>Volá sa po každej aktualizácii obrazu (z vlákna prijímača).</summary>
    public event Action? Updated;

    public static async Task<RfbClient> ConnectAsync(string host, int port, Func<Task<string?>> password, CancellationToken ct = default)
    {
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                try { await tcp.ConnectAsync(host, port, timeout.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new IOException("Počítač neodpovedá.");
                }
            }
            return await OpenAsync(tcp.GetStream(), password, tcp, ct);
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    public static async Task<RfbClient> OpenAsync(Stream stream, Func<Task<string?>> password,
        IDisposable? owner = null, CancellationToken ct = default)
    {
        var client = new RfbClient(stream, owner);
        await client.HandshakeAsync(password, ct);
        return client;
    }

    private async Task HandshakeAsync(Func<Task<string?>> password, CancellationToken ct)
    {
        var version = Encoding.ASCII.GetString(await ReadAsync(12, ct));
        if (!version.StartsWith("RFB ", StringComparison.Ordinal) || !int.TryParse(version.AsSpan(4, 3), out var major)
            || !int.TryParse(version.AsSpan(8, 3), out var minor) || major < 3)
            throw new IOException("Na tomto porte nebeží VNC server.");
        var use = major > 3 || minor >= 8 ? 8 : minor == 7 ? 7 : 3;
        await SendAsync(Encoding.ASCII.GetBytes($"RFB 003.00{use}\n"), ct);

        int security;
        if (use == 3)
        {
            security = (int)await ReadU32Async(ct);
            if (security == 0) throw new IOException(await ReadReasonAsync(ct));
        }
        else
        {
            var count = (await ReadAsync(1, ct))[0];
            if (count == 0) throw new IOException(await ReadReasonAsync(ct));
            var types = await ReadAsync(count, ct);
            // Ak server pozná heslo, použije sa vždy ono.
            security = types.Contains((byte)2) ? 2 : types.Contains((byte)1) ? 1
                : throw new IOException("Server vyžaduje spôsob prihlásenia, ktorý Via.VNC nepozná. " +
                                        "Na serveri povoľte klasické VNC heslo.");
            await SendAsync([(byte)security], ct);
        }

        if (security == 2)
        {
            var challenge = await ReadAsync(16, ct);
            var secret = await password() ?? throw new OperationCanceledException();
            await SendAsync(EncryptChallenge(challenge, secret), ct);
        }
        else if (security != 1) throw new IOException("Nepodporovaný spôsob prihlásenia.");

        if (security == 2 || use == 8)
        {
            if (await ReadU32Async(ct) != 0)
                throw new VncAuthException(use == 8 ? await ReadReasonAsync(ct) : "Nesprávne heslo.");
        }

        await SendAsync([1], ct); // zdieľaná relácia: ostatných pripojených neodpojí
        var init = await ReadAsync(24, ct);
        Resize(BinaryPrimitives.ReadUInt16BigEndian(init), BinaryPrimitives.ReadUInt16BigEndian(init.AsSpan(2)));
        DesktopName = await ReadStringAsync(BinaryPrimitives.ReadUInt32BigEndian(init.AsSpan(20)), ct);

        // 32 bitov na bod, poradie bajtov B, G, R, X.
        await SendAsync([0, 0, 0, 0, 32, 24, 0, 1, 0, 255, 0, 255, 0, 255, 16, 8, 0, 0, 0, 0], ct);
        int[] encodings = [16 /* ZRLE */, 1 /* CopyRect */, 0 /* Raw */, -223 /* zmena rozlíšenia */];
        var message = new byte[4 + encodings.Length * 4];
        message[0] = 2;
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(2), (ushort)encodings.Length);
        for (var i = 0; i < encodings.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(4 + i * 4), encodings[i]);
        await SendAsync(message, ct);
    }

    public static byte[] EncryptChallenge(byte[] challenge, string password)
    {
        // VNC používa prvých 8 znakov hesla a v každom bajte kľúča obrátené poradie bitov.
        var key = new byte[8];
        var bytes = Encoding.Latin1.GetBytes(password);
        for (var i = 0; i < Math.Min(8, bytes.Length); i++)
        {
            var b = bytes[i];
            for (var bit = 0; bit < 8; bit++) key[i] |= (byte)(((b >> bit) & 1) << (7 - bit));
        }
        using var des = DES.Create();
        try { des.Key = key; }
        catch (CryptographicException) { throw new VncAuthException("Toto heslo sa nedá použiť."); }
        return des.EncryptEcb(challenge, PaddingMode.None);
    }

    /// <summary>Prijíma obraz, kým sa spojenie nezatvorí.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        await RequestUpdateAsync(false, ct);
        while (!ct.IsCancellationRequested)
        {
            switch ((await ReadAsync(1, ct))[0])
            {
                case 0: await ReadUpdateAsync(ct); break;
                case 1:
                    var map = await ReadAsync(5, ct);
                    await ReadAsync(BinaryPrimitives.ReadUInt16BigEndian(map.AsSpan(3)) * 6, ct);
                    break;
                case 2: break; // zvonček
                case 3:
                    await ReadAsync(3, ct);
                    await ReadStringAsync(await ReadU32Async(ct), ct);
                    break;
                case var other: throw new IOException($"Neznáma správa od servera ({other}).");
            }
        }
    }

    private async Task ReadUpdateAsync(CancellationToken ct)
    {
        var header = await ReadAsync(3, ct);
        int count = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1));
        var resized = false;
        for (var i = 0; i < count; i++)
        {
            var r = await ReadAsync(12, ct);
            int x = BinaryPrimitives.ReadUInt16BigEndian(r), y = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(2)),
                w = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(4)), h = BinaryPrimitives.ReadUInt16BigEndian(r.AsSpan(6));
            var encoding = BinaryPrimitives.ReadInt32BigEndian(r.AsSpan(8));
            if (encoding == -223)
            {
                Resize(w, h);
                resized = true;
                continue;
            }
            if (x + w > Width || y + h > Height) throw new IOException("Server poslal obraz mimo plochy.");
            if (w == 0 || h == 0) continue;
            switch (encoding)
            {
                case 0:
                    var raw = await ReadAsync(checked(w * h * 4), ct);
                    lock (Sync)
                        for (var row = 0; row < h; row++)
                            for (var col = 0; col < w; col++)
                                Pixels[(y + row) * Width + x + col] =
                                    BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((row * w + col) * 4)) | 0xFF000000;
                    break;
                case 1:
                    var from = await ReadAsync(4, ct);
                    CopyRect(BinaryPrimitives.ReadUInt16BigEndian(from), BinaryPrimitives.ReadUInt16BigEndian(from.AsSpan(2)), x, y, w, h);
                    break;
                case 16:
                    var length = await ReadU32Async(ct);
                    if (length > w * (long)h * 4 + 65536) throw new IOException("Poškodené obrazové údaje.");
                    _compressed.Add(await ReadAsync((int)length, ct));
                    _zlib ??= new ZLibStream(_compressed, CompressionMode.Decompress, leaveOpen: true);
                    lock (Sync) DecodeZrle(x, y, w, h);
                    break;
                default: throw new IOException($"Server použil nepodporované kódovanie ({encoding}).");
            }
        }
        Updated?.Invoke();
        await RequestUpdateAsync(!resized, ct);
    }

    private void CopyRect(int sx, int sy, int x, int y, int w, int h)
    {
        if (sx + w > Width || sy + h > Height) throw new IOException("Server poslal obraz mimo plochy.");
        lock (Sync)
            for (var i = 0; i < h; i++)
            {
                var row = sy < y ? h - 1 - i : i; // zdroj a cieľ sa môžu prekrývať
                Array.Copy(Pixels, (sy + row) * Width + sx, Pixels, (y + row) * Width + x, w);
            }
    }

    private void DecodeZrle(int x, int y, int w, int h)
    {
        var tile = new uint[64 * 64];
        var palette = new uint[128];
        for (var ty = 0; ty < h; ty += 64)
            for (var tx = 0; tx < w; tx += 64)
            {
                int tw = Math.Min(64, w - tx), th = Math.Min(64, h - ty), size = tw * th;
                int mode = Byte();
                if (mode == 0)
                    for (var i = 0; i < size; i++) tile[i] = Pixel();
                else if (mode == 1)
                    tile.AsSpan(0, size).Fill(Pixel());
                else if (mode <= 16)
                {
                    for (var i = 0; i < mode; i++) palette[i] = Pixel();
                    var bits = mode == 2 ? 1 : mode <= 4 ? 2 : 4;
                    for (var row = 0; row < th; row++)
                    {
                        int current = 0, left = 0;
                        for (var col = 0; col < tw; col++)
                        {
                            if (left == 0) { current = Byte(); left = 8; }
                            left -= bits;
                            var index = (current >> left) & ((1 << bits) - 1);
                            tile[row * tw + col] = index < mode ? palette[index] : throw Corrupt();
                        }
                    }
                }
                else if (mode == 128)
                    for (var i = 0; i < size;)
                    {
                        var color = Pixel();
                        var run = RunLength();
                        if (run > size - i) throw Corrupt();
                        tile.AsSpan(i, run).Fill(color);
                        i += run;
                    }
                else if (mode >= 130)
                {
                    var colors = mode - 128;
                    for (var i = 0; i < colors; i++) palette[i] = Pixel();
                    for (var i = 0; i < size;)
                    {
                        int code = Byte(), index = code & 127;
                        var run = code >= 128 ? RunLength() : 1;
                        if (index >= colors || run > size - i) throw Corrupt();
                        tile.AsSpan(i, run).Fill(palette[index]);
                        i += run;
                    }
                }
                else throw Corrupt();

                for (var row = 0; row < th; row++)
                    Array.Copy(tile, row * tw, Pixels, (y + ty + row) * Width + x + tx, tw);
            }

        int Byte()
        {
            var b = _zlib!.ReadByte();
            return b >= 0 ? b : throw Corrupt();
        }
        uint Pixel() => 0xFF000000u | (uint)(Byte() | Byte() << 8 | Byte() << 16);
        int RunLength()
        {
            var total = 1;
            int b;
            do
            {
                b = Byte();
                total += b;
                if (total > 64 * 64) throw Corrupt();
            } while (b == 255);
            return total;
        }
        static IOException Corrupt() => new("Poškodené obrazové údaje.");
    }

    private void Resize(int width, int height)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide || (long)width * height > MaxPixels)
            throw new IOException("Server ohlásil neplatné rozlíšenie.");
        lock (Sync)
        {
            Width = width;
            Height = height;
            Pixels = new uint[width * height];
        }
    }

    private Task RequestUpdateAsync(bool incremental, CancellationToken ct)
    {
        var m = new byte[10];
        m[0] = 3;
        m[1] = incremental ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(6), (ushort)Width);
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(8), (ushort)Height);
        return SendAsync(m, ct);
    }

    /// <summary>Kláves podľa X11 keysym.</summary>
    public Task SendKeyAsync(uint keysym, bool down)
    {
        var m = new byte[8];
        m[0] = 4;
        m[1] = down ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(4), keysym);
        return SendAsync(m, default);
    }

    /// <summary>Tlačidlá: bit 0 ľavé, 1 stredné, 2 pravé, 3 koliesko hore, 4 dole.</summary>
    public Task SendPointerAsync(int x, int y, byte buttons)
    {
        var m = new byte[6];
        m[0] = 5;
        m[1] = buttons;
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(2), (ushort)Math.Clamp(x, 0, Width - 1));
        BinaryPrimitives.WriteUInt16BigEndian(m.AsSpan(4), (ushort)Math.Clamp(y, 0, Height - 1));
        return SendAsync(m, default);
    }

    private async Task SendAsync(byte[] data, CancellationToken ct)
    {
        await _write.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(data, ct).ConfigureAwait(false);
            await _stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally { _write.Release(); }
    }

    private async Task<byte[]> ReadAsync(int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        await _stream.ReadExactlyAsync(buffer, ct).ConfigureAwait(false);
        return buffer;
    }

    private async Task<uint> ReadU32Async(CancellationToken ct) =>
        BinaryPrimitives.ReadUInt32BigEndian(await ReadAsync(4, ct).ConfigureAwait(false));

    private async Task<string> ReadStringAsync(uint length, CancellationToken ct)
    {
        if (length > 1 << 20) throw new IOException("Server poslal príliš dlhý text.");
        return Encoding.UTF8.GetString(await ReadAsync((int)length, ct).ConfigureAwait(false));
    }

    private async Task<string> ReadReasonAsync(CancellationToken ct)
    {
        var reason = await ReadStringAsync(await ReadU32Async(ct), ct);
        return "Server odmietol pripojenie: " + (reason.Length > 300 ? reason[..300] : reason);
    }

    public void Dispose()
    {
        _stream.Dispose();
        _owner?.Dispose();
    }

    // Vstup pre jeden súvislý zlib prúd, ktorý prichádza po častiach.
    private sealed class ChunkStream : Stream
    {
        private byte[] _data = [];
        private int _position;

        public void Add(byte[] chunk)
        {
            var rest = _data.AsSpan(_position);
            var next = new byte[rest.Length + chunk.Length];
            rest.CopyTo(next);
            chunk.CopyTo(next, rest.Length);
            _data = next;
            _position = 0;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = Math.Min(count, _data.Length - _position);
            Array.Copy(_data, _position, buffer, offset, n);
            _position += n;
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
