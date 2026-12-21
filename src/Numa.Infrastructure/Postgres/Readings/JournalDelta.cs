using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Numa.Web.Services;

// The same passage and menu can recur with little more than the clock,
// revision and counters changed. Compare only small entries in the current
// 64-turn block. Larger or unrelated entries remain independent UTF-8 JSON.
internal sealed class JournalDelta
{
    private const byte Patch=2;
    private const int Checksum=8;
    private const int Header=2+Checksum;
    private const int MaximumEdits=32;
    private const int Window=16;
    internal const int BlockSize = 64;
    private readonly byte[]?[] recent=new byte[Window][];

    internal JournalDelta Copy()
    {
        var copy=new JournalDelta();
        recent.CopyTo(copy.recent,0);
        return copy;
    }

    private void Keep(byte[] entry,int index) =>
        recent[index%Window]=entry.Length is >=256 and <=4096 ? entry : null;

    internal byte[] Encode(byte[] current,int index)
    {
        var encoded=current.Length is >=256 and <=4096 ? Compact(current,index) : current;
        Keep(current,index);
        return encoded;
    }

    private byte[] Compact(byte[] current,int index)
    {
        Span<byte> patch=stackalloc byte[Header+MaximumEdits*3];
        for(int distance=1;distance<=Math.Min(Window,index%BlockSize);distance++)
        {
            var previous=recent[(index-distance)%Window];
            if(previous==null || current.Length!=previous.Length) continue;
            int cursor=Header;
            bool fits=true;
            for(int i=0;i<current.Length;i++)
            {
                if(previous[i]==current[i]) continue;
                if(cursor==patch.Length) { fits=false;break; }
                BinaryPrimitives.WriteUInt16LittleEndian(patch[cursor..],(ushort)i);
                patch[cursor+2]=current[i];
                cursor+=3;
            }
            if(!fits) continue;
            patch[0]=Patch;
            patch[1]=(byte)distance;
            SHA256.HashData(current).AsSpan(0,Checksum).CopyTo(patch[2..]);
            return patch[..cursor].ToArray();
        }
        return current;
    }

    internal byte[] Decode(byte[] entry,int index)
    {
        if(entry.Length>0 && entry[0]=='{')
        {
            Keep(entry,index);
            return entry;
        }
        if(entry.Length<Header || entry[0]!=Patch || entry[1]==0 || entry[1]>Math.Min(Window,index%BlockSize) ||
            entry.Length>Header+MaximumEdits*3 || (entry.Length-Header)%3!=0 ||
            recent[(index-entry[1])%Window] is not { } previous)
            throw new InvalidDataException("Invalid journal delta.");
        var result=previous.ToArray();
        int last=-1;
        for(int i=Header;i<entry.Length;i+=3)
        {
            int offset=BinaryPrimitives.ReadUInt16LittleEndian(entry.AsSpan(i));
            if(offset<=last || offset>=result.Length)
                throw new InvalidDataException("Invalid journal offset.");
            result[offset]=entry[i+2];
            last=offset;
        }
        if(!SHA256.HashData(result).AsSpan(0,Checksum).SequenceEqual(entry.AsSpan(2,Checksum)))
            throw new InvalidDataException("The journal delta does not match the recorded entry.");
        Keep(result,index);
        return result;
    }
}
