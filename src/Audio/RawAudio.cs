namespace MaysaPad;

// A raw stream has no reliable sample rate or channel count. These are only
// supplied after an explicit choice in the local import dialog.
internal sealed record RawEncoding(string Id,string Label,int Bytes)
{
    public override string ToString()=>Label;
    public string Format=>Id switch{
        "alaw"=>"A-law", "mulaw"=>"µ-law", _=>"PCM "+(Bytes*8)
    };
}

internal sealed record RawAudio(RawEncoding Encoding,int Rate,int Channels)
{
    public static RawEncoding[] Encodings => [
        new("s16le","16 bit PCM (LE)",2),new("s24le","24 bit PCM (LE)",3),new("s32le","32 bit PCM (LE)",4),
        new("f32le",Strings.Get("Float32LE"),4),new("f64le",Strings.Get("Float64LE"),8),
        new("u8",Strings.Get("Unsigned8"),1),new("s8",Strings.Get("Signed8"),1),
        new("s16be","16 bit PCM (BE)",2),new("s24be","24 bit PCM (BE)",3),new("s32be","32 bit PCM (BE)",4),
        new("f32be",Strings.Get("Float32BE"),4),new("f64be",Strings.Get("Float64BE"),8),
        new("u16le",Strings.Get("Unsigned16LE"),2),new("u16be",Strings.Get("Unsigned16BE"),2),
        new("u24le",Strings.Get("Unsigned24LE"),3),new("u24be",Strings.Get("Unsigned24BE"),3),
        new("u32le",Strings.Get("Unsigned32LE"),4),new("u32be",Strings.Get("Unsigned32BE"),4),
        new("alaw","G.711 A-law",1),new("mulaw","G.711 µ-law",1)
    ];
    public static readonly int[] Rates=[8000,11025,12000,16000,22050,24000,32000,44100,48000,64000,88200,96000,176400,192000,352800,384000];
    public static readonly int[] ChannelCounts=[1,2,4,6,8];
    public static string[] ChannelLabels => ["Mono","Stereo",Strings.Get("FourChannels"),"5.1","7.1"];
    public static readonly string FileFilter=string.Join(';',new[]{"*.pcm","*.raw","*.ulaw","*.al","*.ul","*.g711","*.pcm16"}
        .Concat(Encodings.Select(e=>"*."+e.Id)));

    public static RawEncoding? Hint(string path)
    {
        string id=Path.GetExtension(path).TrimStart('.').ToLowerInvariant() switch{
            "pcm" or "pcm16" or "raw"=>"s16le",
            "ulaw" or "ul" or "g711"=>"mulaw",
            "al"=>"alaw",
            var other=>other
        };
        return Encodings.FirstOrDefault(e=>e.Id==id);
    }
    public double Duration(long size)=>size/(double)(Encoding.Bytes*Rate*Channels);
    public string? Problem(long size)
    {
        if(!Encodings.Contains(Encoding) || !Rates.Contains(Rate) || !ChannelCounts.Contains(Channels))
            return Strings.Get("CheckAudioFormat");
        if(size<=0 || size%(Encoding.Bytes*Channels)!=0)return Strings.Get("MismatchedAudioSize");
        if(Duration(size)>300)return Strings.Get("ClipTooLong");
        return null;
    }
}

internal sealed class RawOptionsNeeded(long size, RawEncoding suggested) : IOException
{
    public long Size=>size;
    public RawEncoding Suggested=>suggested;
}
