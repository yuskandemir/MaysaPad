# Components and redistribution

The [MIT license](LICENSE) covers the MaysaPad project. Dependencies and external tools retain their own terms. The installer and portable application include [license notices](licenses/Dependencies.txt).

| Component | Role | Terms and source |
| --- | --- | --- |
| .NET and Windows Desktop 10.0.16 | Self-contained WPF runtime | [Runtime](licenses/DotNet.txt), [Desktop](licenses/Desktop.txt), [third-party notices](licenses/DotNet-ThirdParty.txt) |
| [NAudio 2.2.1](https://github.com/naudio/NAudio) and modules | Windows audio and file handling | [MIT](licenses/NAudio.txt) |
| [Microsoft.Data.Sqlite.Core 10.0.13](https://www.nuget.org/packages/Microsoft.Data.Sqlite.Core/10.0.13) | SQLite access | [MIT](licenses/DotNet.txt) |
| [SQLitePCLRaw](https://github.com/ericsink/SQLitePCL.raw) core 2.1.13 and winsqlite3 provider 2.1.11 | Bindings to Windows SQLite | [Apache 2.0](licenses/Apache-2.0.txt) |
| [FFmpeg](https://ffmpeg.org/) | Separate local decoder | [LGPL v3 or later](licenses/FFmpeg-LGPL-3.0.txt), [GPL v3 text](licenses/FFmpeg-GPL-3.0.txt) |
| [Standard VB-CABLE](https://www.vb-cable.com/) | Optional Windows audio driver | [VB-Audio notice](setup/VB-CABLE.txt) and [distribution terms](https://vb-audio.com/Services/licensing.htm) |
| [Inno Setup](https://jrsoftware.org/isinfo.php) 7.1.1 | Windows installer | [Inno Setup license](https://jrsoftware.org/files/is/license.txt) |

## FFmpeg

The application packages the unmodified Win64 LGPL command-line executable as a compressed resource. It runs in a separate process on import. See the recorded [configuration](licenses/FFmpeg-Build.txt), [versions and hashes](licenses/FFmpeg.txt), [source revision](https://github.com/FFmpeg/FFmpeg/tree/fc652537fd46691a7f29c9dcd2de4aaca45cec6f) and [build recipe](https://github.com/FFmpeg-Builds/FFmpeg-Builds/tree/ffcad35d070bd4931eca7d11357d5bf17a106f5a).

Distribute `MaysaPad-1.0.0-ffmpeg.zip` alongside the matching application and setup files. It includes the executable, both source snapshots, build configuration and license texts. The setup already contains the decoder, so a normal installation only needs the setup file.

## VB-CABLE

VB-CABLE is donationware from VB-Audio Software. [Donations and license purchases are welcome](https://vb-audio.com/Services/licensing.htm). The installer embeds the original standard Windows archive unchanged. The user can omit it. The portable ZIP omits it. Additional cables and driver source code are outside this distribution. See the section “VB-CABLE Distribution with another product” in the [vendor’s terms](https://vb-audio.com/Services/licensing.htm). Preserve the vendor name, donationware notice and support links. Check the separate licensing conditions for professional deployments, particularly when end users cannot identify or support the driver independently.
