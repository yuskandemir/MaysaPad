using Microsoft.Data.Sqlite;
using System.Text.Json;
using System.Security.Cryptography;
namespace MaysaPad;

internal sealed class Library : IDisposable
{
    readonly SqliteConnection db;
    readonly string sounds;
    readonly MediaDecoder decoder;
    static Library() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    public Library(string root)
    {
        decoder = new MediaDecoder(root);
        sounds = Directory.CreateDirectory(Path.Combine(root, "Sounds")).FullName;
        db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(root, "MaysaPad.db"), Pooling=false
        }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS clips (file TEXT PRIMARY KEY, data TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS prefs (id INTEGER PRIMARY KEY, data TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT COUNT(*) FROM prefs";
        if ((long)cmd.ExecuteScalar()! == 0)
        {
            Demo(Strings.Get("Notification"), [660, 990], .18);
            Demo(Strings.Get("LevelUp"), [523.25, 659.25, 784, 1046.5], .115);
            Demo(Strings.Get("Countdown"), [440,440,440,880], .42);
            Save(new Settings());
        }
    }
    // Generate small original test tones locally, with a smooth attack and decay.
    void Demo(string name, double[] notes, double beat)
    {
        const int rate=48000;
        int duration = (int)((notes.Length*beat+.65)*rate);
        using var stream=new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36+duration*2); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate);
        w.Write(rate*2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(duration*2);
        for (int i=0;i<duration;i++)
        {
            double v=0;
            for(int j=0;j<notes.Length;j++)
            {
                double t=i/(double)rate-j*beat;
                if (t<0) break;
                double phase=2*Math.PI*t*notes[j];
                v+=(Math.Sin(phase)+.12*Math.Sin(2*phase))*Math.Min(t*180,1)*Math.Exp(-t*8);
            }
            w.Write((short)(11500*v));
        }
        var bytes = stream.ToArray();
        var c=new Clip {Name=name, File=Convert.ToHexString(SHA256.HashData(bytes))+".wav", Seconds=duration/(double)rate};
        File.WriteAllBytes(PathOf(c),bytes);
        Save(c);
    }
    public string PathOf(Clip c)
    {
        if (Path.GetFileName(c.File)!=c.File || c.File.Length!=68 ||
            !c.File[..64].All(Uri.IsHexDigit) || c.File[64..] is not (".wav" or ".mp3"))
            throw new InvalidDataException(Strings.Get("InvalidClip"));
        return Path.Combine(sounds,c.File);
    }
    public List<Clip> Load()
    {
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT data FROM clips ORDER BY rowid DESC";
        using var reader=cmd.ExecuteReader();
        List<Clip> clips=[];
        while(reader.Read()) {
            var c=JsonSerializer.Deserialize<Clip>(reader.GetString(0))!;
            PathOf(c); clips.Add(c);
        }
        return clips;
    }
    public Settings ReadSettings() {
        using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT data FROM prefs WHERE id=1";
        return JsonSerializer.Deserialize<Settings>((string)cmd.ExecuteScalar()!)!;
    }
    void Write(string sql,string file,string data)
    {
        using var cmd=db.CreateCommand();
        cmd.CommandText=sql;
        cmd.Parameters.AddWithValue("$file",file);
        cmd.Parameters.AddWithValue("$data",data);
        cmd.ExecuteNonQuery();
    }
    public void Save(Settings s)=>Write("INSERT OR REPLACE INTO prefs VALUES(1,$data)","",JsonSerializer.Serialize(s));
    public void Save(Clip c)=>Write("INSERT INTO clips VALUES($file,$data) ON CONFLICT(file) DO UPDATE SET data=excluded.data",c.File,JsonSerializer.Serialize(c));
    public void Remove(Clip c)
    {
        var path=PathOf(c);
        Write("DELETE FROM clips WHERE file=$file",c.File,"");
        try { File.Delete(path); } catch(IOException) { } catch(UnauthorizedAccessException) { }
    }
    // Legacy files keep their old hashes and database keys. All other inputs
    // are decoded once to media the existing playback and preview engines share.
    public async Task<Clip> PrepareAsync(string source,CancellationToken cancellation=default, RawAudio? raw=null)
    {
        cancellation.ThrowIfCancellationRequested();
        string ext=Path.GetExtension(source).ToLowerInvariant();
        if (ext.Length is <2 or >13 || !ext[1..].All(char.IsAsciiLetterOrDigit)) ext=".bin";
        string prefix=Path.Combine(sounds,".import-"+Guid.NewGuid().ToString("N"));
        string input=prefix+ext, pcm=prefix+".out.wav";
        try
        {
            // The snapshot makes even network/cloud and Unicode filenames seekable
            // to the decoder and prevents input changes during our validation.
            bool mightBeMp3=false;
            await using (var original=File.OpenRead(source))
            {
                if (original.Length > 128L*1024*1024) throw new InvalidDataException(Strings.Get("LargeFile"));
                if (original.Length==0) throw new InvalidDataException(Strings.Get("EmptyFile"));
                if(raw==null && original.Length>=12)
                {
                    var header=new byte[12];
                    await original.ReadExactlyAsync(header,cancellation).ConfigureAwait(false);
                    original.Position=0;
                    if(header.AsSpan(0,4).SequenceEqual("RIFF"u8) && header.AsSpan(8,4).SequenceEqual("WAVE"u8))
                        ext=".wav";
                    // Archive IDs for pre-0.4 MP3s must survive file renaming.
                    else mightBeMp3=header.AsSpan(0,3).SequenceEqual("ID3"u8) || (header[0]==0xff && (header[1]&0xe6)==0xe2);
                    input=prefix+ext;
                }
                await using var copy=new FileStream(input,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                await original.CopyToAsync(copy,cancellation).ConfigureAwait(false);
            }
            string name=Path.GetFileNameWithoutExtension(source).Trim();
            if (name.Length==0) name=Path.GetFileName(source);
            string format="WAV", media=input;
            string? id=null;
            if (raw==null && (ext is ".wav" or ".mp3" || mightBeMp3))
            {
                // Do not duplicate an existing 0.1–0.3 import or a built-in clip.
                string existing=await Identity(input,mightBeMp3?".mp3":ext,cancellation).ConfigureAwait(false);
                string legacy=Path.Combine(sounds,existing);
                if (File.Exists(legacy))
                    return new Clip { Name=name, File=existing, Seconds=AudioEngine.Duration(legacy) };
                if (ext==".wav" && UsablePcm(input)) id=existing;
            }
            if (id==null)
            {
                try { format=await decoder.DecodeAsync(input,pcm,cancellation,raw).ConfigureAwait(false); }
                catch(InvalidDataException) when(raw==null && RawAudio.Hint(source) is { } hint)
                {
                    throw new RawOptionsNeeded(new FileInfo(input).Length,hint);
                }
                media=pcm;
                id=await Identity(media,".wav",cancellation).ConfigureAwait(false);
            }
            double seconds=AudioEngine.Duration(media);
            var c=new Clip {Name=name, File=id, Seconds=seconds, SourceFormat=format};
            cancellation.ThrowIfCancellationRequested();
            if (!File.Exists(PathOf(c))) File.Move(media,PathOf(c));
            return c;
        }
        finally
        {
            await CleanupImportAsync(input, pcm).ConfigureAwait(false);
        }
    }

    // Each import owns exactly these two paths. A cancelled decoder can briefly
    // retain a file handle, even after Windows signals that the process exited.
    internal static Task CleanupImportAsync(string input, string pcm) =>
        Task.WhenAll(RemoveSnapshotAsync(input), RemoveSnapshotAsync(pcm));

    static async Task RemoveSnapshotAsync(string path)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        for (int delay = 10; ; delay *= 2)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (IOException ex) when (ex.HResult == sharingViolation && delay <= 320)
            {
                // Cleanup must finish even when the import token was cancelled.
                await Task.Delay(delay).ConfigureAwait(false);
            }
        }
    }

    static bool UsablePcm(string path)
    {
        try
        {
            using var wave=new NAudio.Wave.WaveFileReader(path);
            var f=wave.WaveFormat;
            if (f.Encoding!=NAudio.Wave.WaveFormatEncoding.Pcm || f.Channels is not (1 or 2)
                || f.BitsPerSample is not (8 or 16 or 24 or 32) || f.SampleRate is <8000 or >192000
                || f.BlockAlign!=f.BitsPerSample/8*f.Channels || f.AverageBytesPerSecond!=f.BlockAlign*f.SampleRate
                || wave.Length<=0 || wave.Length%f.BlockAlign!=0) return false;
            return AudioEngine.Duration(path)>0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    static async Task<string> Identity(string path,string extension,CancellationToken token)
    {
        await using var file=File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file,token).ConfigureAwait(false))+extension;
    }

    public void Dispose() { decoder.Dispose();db.Dispose(); }
}
