using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace MaysaPad;

// The decoder is a separate, local program. Only the importer may launch it.
// Neither the wave view nor the real-time audio callbacks need a subprocess.
internal sealed class MediaDecoder(string root) : IDisposable
{
    const string Hash = "83198913F5044A395D981170AB47FE3300357BE0FA7595A7BE22CBC276F6C174";
    readonly string directory = Path.Combine(root, "Tools", "ffmpeg-" + Hash[..12]);
    readonly object gate = new();
    FileStream? verified;
    bool disposed;

    // Only self-contained media. No playlists, scripts, capture devices, external
    // manifests or network transports. The filename is never a command line.
    const string Containers =
        "3dostr,4xm,aa,aac,aax,ac3,ac4,ace,acm,act,adf,adp,ads,adx,aea,afc,aiff,aix,alaw,alp,amr,amrnb,amrwb," +
        "anm,apac,apc,ape,apm,aptx,aptx_hd,argo_asf,argo_brp,argo_cvg,asf,asf_o,ast,au,avi,avr,avs,bethsoftvid," +
        "bfi,bfstm,bink,binka,bit,bmv,boa,bonk,brstm,c93,caf,cdxl,codec2,codec2raw,daud,dcstr,derf,dfa,dfpwm," +
        "dhav,dsf,dsicin,dss,dts,dtshd,dv,dxa,ea,ea_cdata,eac3,epaf,film_cpk,flac,flic,flv,fsb,fwse,g722," +
        "g723_1,g726,g726le,g728,g729,gdv,genh,gsm,gxf,hca,hcom,hnm,hxvs,iamf,idcin,iff,ifv,ilbc,ipmovie," +
        "ircam,iss,ivr,jv,kux,kvag,laf,lc3,libgme,libopenmpt,live_flv,lmlm4,loas,luodat,lvf,lxf,matroska,webm," +
        "mca,mgsts,mlp,mlv,mm,mmf,mods,moflex,mov,mp4,m4a,3gp,3g2,mj2,mp3,mpc,mpc8,mpeg,mpegts,msf,msp,mtaf," +
        "mtv,mulaw,musx,mv,mvi,mxf,mxg,nistsphere,nsp,nsv,nut,nuv,ogg,oma,osq,paf,pdv,pmp,pp_bnk,psxstr,pva," +
        "pvf,qcp,qoa,r3d,redspark,rka,rl2,rm,roq,rpl,rsd,rso,s337m,sbc,scd,sdns,sdr2,sds,sdx,sga,shn,siff," +
        "simbiosis_imx,sln,smjpeg,smk,smush,sol,sox,spdif,svag,svs,swf,tak,thp,tiertexseq,tmv,truehd,tta,ty," +
        "usm,vag,vidc,vividas,vivo,vmd,voc,vpk,vqf,w64,wady,wav,wavarc,wc3movie,wsaud,wsd,wsvqa,wtv,wv,wve," +
        "xa,xmd,xmv,xvag,xwma,yop";

    // Keep the checked file open with read sharing. An edited or stale cache is
    // replaced atomically from the embedded copy before the first use.
    internal string Executable()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (verified != null) return verified.Name;
            Directory.CreateDirectory(directory);
            string target = Path.Combine(directory,"ffmpeg.exe");
            if (File.Exists(target)) verified = Verify(target);
            if (verified == null)
            {
                string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    Extract(temp);
                    using (var check = Verify(temp))
                        if (check == null) throw new InvalidDataException(Strings.Get("DecoderVerificationFailed"));
                    File.Move(temp,target,true);
                    verified = Verify(target) ?? throw new InvalidDataException(Strings.Get("DecoderVerificationFailed"));
                }
                finally { File.Delete(temp); }
            }
            return verified.Name;
        }
    }

    // Only the first import with an empty cache needs the large payload assembly.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Extract(string path)
    {
        try { CodecPack.Payload.Extract(path); }
        catch (InvalidDataException ex) { throw new InvalidDataException(Strings.Get("DecoderMissing"), ex); }
    }

    static FileStream? Verify(string path)
    {
        var stream = File.OpenRead(path);
        try
        {
            if (stream.Length == 133768192 && Convert.ToHexString(SHA256.HashData(stream)) == Hash)
                return stream;
        }
        catch { stream.Dispose(); throw; }
        stream.Dispose();
        return null;
    }

    public void Dispose()
    {
        lock (gate) { disposed=true; verified?.Dispose(); verified=null; }
    }

    public async Task<string> DecodeAsync(string input, string output, CancellationToken cancellation,RawAudio? raw=null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (raw?.Problem(new FileInfo(input).Length) is string why)throw new InvalidDataException(why);
        var info = new ProcessStartInfo(Executable()) {
            WorkingDirectory=directory, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardError=true, RedirectStandardOutput=true
        };
        info.Environment.Remove("FFREPORT");
        info.Environment["AV_LOG_FORCE_NOCOLOR"]="1";
        // Keep one extra second to detect overlong sources without saving a
        // silently truncated five-minute clip. Output has a deterministic header.
        string[] args=[
            "-hide_banner","-nostdin","-nostats","-abort_on","empty_output","-n","-max_alloc","134217728",
            "-protocol_whitelist","file","-format_whitelist",raw?.Encoding.Id??Containers,
            "-threads","2","-filter_threads","1",
            .. (raw is null ? Array.Empty<string>() : new[]{"-f",raw.Encoding.Id,
                "-ar",raw.Rate.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-ac",raw.Channels.ToString(System.Globalization.CultureInfo.InvariantCulture)}),
            "-i",input,
            "-map","0:a:0","-vn","-sn","-dn","-map_metadata","-1","-map_chapters","-1",
            "-t","301","-af","aformat=channel_layouts=mono|stereo","-ar","48000","-c:a","pcm_s24le",
            "-fflags","+bitexact","-flags:a","+bitexact","-f","wav","pipe:1"
        ];
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = new Process {StartInfo=info};
        string container="", codec="";
        bool missingStream=false;
        // Inspect short machine-generated stream labels only. Do not accumulate
        // metadata, echo filenames or persist diagnostics from a user's file.
        process.ErrorDataReceived += (_, ev) => {
            if (ev.Data is not { Length: >0 and <2048 } line) return;
            if (line.StartsWith("Input #0, ",StringComparison.Ordinal) && container=="")
                container=Token(line[10..]);
            if (line.StartsWith("  Stream #0:",StringComparison.Ordinal) && codec=="" &&
                line.IndexOf(": Audio: ",StringComparison.Ordinal) is int i && i>=0)
                codec=Token(line[(i+9)..]);
            if (line.Contains("matches no streams",StringComparison.Ordinal)) missingStream=true;
        };
        cancellation.ThrowIfCancellationRequested();
        try
        {
            if (!process.Start()) throw new InvalidOperationException(Strings.Get("DecoderStartFailed"));
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException(Strings.Get("DecoderRunFailed"),ex);
        }
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        void Stop()
        {
            try { if(!process.HasExited)process.Kill(); } catch (InvalidOperationException) { }
        }
        using var registration=deadline.Token.Register(Stop);
        try
        {
            process.BeginErrorReadLine();
            await StorePcm(process.StandardOutput.BaseStream,output,deadline.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new InvalidDataException(Strings.Get("DecoderTimeout"));
        }
        finally
        {
            if (!process.HasExited)
            {
                Stop();
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
        cancellation.ThrowIfCancellationRequested();
        if (process.ExitCode!=0 || !File.Exists(output))
            throw new InvalidDataException(missingStream ? Strings.Get("NoAudioTrack") :
                Strings.Get("DecodeFailed"));
        return raw?.Encoding.Format ?? Label(container,codec,Path.GetExtension(input).TrimStart('.').ToUpperInvariant());
    }

    // The bundled encoder sends 24-bit PCM in a WAVEFORMATEXTENSIBLE pipe.
    // Its size fields are unknown until EOF. Read the declared channel count
    // and have the same writer used by the app finalize an ordinary PCM WAV.
    // A mono file keeps its level and one channel. Surround is mixed to stereo.
    static async Task StorePcm(Stream pipe,string path,CancellationToken token)
    {
        var header=new byte[68];
        int received=await pipe.ReadAtLeastAsync(header,header.Length,false,token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if(received==0)return; // FFmpeg can report "no audio" without producing bytes.
        int channels=BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(22));
        if(received!=header.Length || !header.AsSpan(0,4).SequenceEqual("RIFF"u8) ||
            !header.AsSpan(8,8).SequenceEqual("WAVEfmt "u8) || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16))!=40 ||
            channels is not (1 or 2) || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24))!=48000 ||
            BinaryPrimitives.ReadInt16LittleEndian(header.AsSpan(34))!=24 ||
            BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(44))!=1 ||
            !header.AsSpan(60,4).SequenceEqual("data"u8))
            throw new InvalidDataException(Strings.Get("UnknownDecodedFormat"));
        var format=new NAudio.Wave.WaveFormat(48000,24,channels);
        using var writer=new NAudio.Wave.WaveFileWriter(path,format);
        var buffer=new byte[96*1024];
        long size=0;
        while(true)
        {
            int read=await pipe.ReadAsync(buffer,token).ConfigureAwait(false);
            if(read==0)break;
            size+=read;
            if(size>300L*format.AverageBytesPerSecond)throw new InvalidOperationException(Strings.Get("ClipTooLong"));
            writer.Write(buffer,0,read);
        }
        token.ThrowIfCancellationRequested();
        if(size%format.BlockAlign!=0)throw new InvalidDataException(Strings.Get("AudioIncomplete"));
    }

    static string Token(string text)
    {
        int end=0;
        while (end<text.Length && end<16 && (char.IsAsciiLetterOrDigit(text[end]) || text[end]=='_')) end++;
        return text[..end].ToUpperInvariant();
    }

    static string Label(string container,string codec,string ext) => container switch {
        "MOV" when ext is "M4A" or "M4B" or "M4R" or "MP4" or "MOV" or "3GP" or "3G2" or "3GA" => ext,
        "MOV" => codec=="ALAC" ? "ALAC" : "MP4",
        "MATROSKA" => ext is "WEBM" or "WEBA" ? "WebM" : ext=="MKA" ? "MKA" : "MKV",
        "OGG" when codec is "OPUS" or "FLAC" or "SPEEX" => codec,
        "ASF" or "ASF_O" => codec.StartsWith("WMA",StringComparison.Ordinal) ? "WMA" : "ASF",
        "MP3" when codec is "MP1" or "MP2" => codec,
        "LIBOPENMPT" or "LIBGME" => ext is "MOD" or "XM" or "IT" or "S3M" or "VGM" or "NSF" ? ext : "MOD",
        "WV" => "WavPack",
        "MPC8" => "MPC",
        "AMRNB" or "AMRWB" => "AMR",
        "" => codec.Length>0 ? codec : Strings.Get("Audio"),
        _ => container
    };
}
