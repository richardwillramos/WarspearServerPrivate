namespace Warspear.Common.Protocol;

public class PacketBuffer
{
    private byte[] _data = Array.Empty<byte>();
    private int _length;

    public int Length => _length;

    public void Append(byte[] chunk)
    {
        int newLen = _length + chunk.Length;
        if (newLen > _data.Length)
            Array.Resize(ref _data, Math.Max(newLen, 256));
        Buffer.BlockCopy(chunk, 0, _data, _length, chunk.Length);
        _length = newLen;
    }

    public byte[] Peek(int n) => _data[..Math.Min(n, _length)];

    public byte[] Consume(int n)
    {
        int count = Math.Min(n, _length);
        var result = new byte[count];
        Buffer.BlockCopy(_data, 0, result, 0, count);
        _length -= count;
        if (_length > 0)
            Buffer.BlockCopy(_data, count, _data, 0, _length);
        return result;
    }

    public int Find(byte[] needle)
    {
        for (int i = 0; i <= _length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (_data[i + j] != needle[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }

    public byte[] ToArray() => _data[.._length];

    public void Clear() { _length = 0; }
}
