# MaysaPad microphone lab

This directory contains an experimental Windows x64 capture effect and an independent test receiver. Loading the effect in a protected Windows audio process on a USB microphone remains unverified. For the supported sending path, use the [user guide](../../docs/UserGuide.txt). See [driver packaging](../driver/README.md) for the hardware and signing requirements.

## Components

| Component | Responsibility |
| --- | --- |
| [AudioEngine.cs](../../src/Audio/AudioEngine.cs) | Selects one send path. Direct mode does not open a microphone capture session. Preview uses a separate local output. |
| [DirectSender.cs](../../src/Audio/DirectSender.cs) | Selects receivers already active at the time of the key press. Monitors the stream during preparation and playback. The sender thread sleeps while idle. |
| [DirectRing.cs](../../src/Audio/DirectRing.cs) | Applies the 3 ms clip fades, resamples 48 kHz stereo to 44.1 kHz with WDL when needed and keeps a cursor per receiver. |
| [Microphone.cpp](Microphone.cpp) | Implements the COM class, discovery, format negotiation and preparation. It refuses render endpoints and ambiguous directions. |
| [Transport.h](Transport.h) and [Protocol.h](Protocol.h) | Allocate shared memory scoped to a session, endpoint and stream. Microphone samples never enter the shared buffer. |
| [Reader.h](Reader.h) and [MixCore.h](core/MixCore.h) | Check command generation and timestamps before mixing the current block. Without a clip, input passes through unchanged. |
| [LabHost.cpp](LabHost.cpp) | Loads the DLL by path. Exercises COM and audio processing against synthetic endpoints without accessing the host microphone. |

## Windows integration

The prototype uses a stream effect (SFX) per capture stream. Its COM class ID is `{673266D4-15B4-4172-9EF8-0571C19B26AF}` and its effect ID is `{F0313302-6FA8-42CF-870D-4467E3C22E62}`. The DLL exports only `DllGetClassObject` and `DllCanUnloadNow` and has no self-registration entry point. See the [APO architecture](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/audio-processing-object-architecture) and [implementation requirements](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/implementing-audio-processing-objects).

- `APOInitSystemEffects2` and [APOInitSystemEffects3](https://learn.microsoft.com/en-us/windows/win32/api/audioengineextensionapo/ns-audioengineextensionapo-apoinitsystemeffects3) support the Default and Communications modes. Discovery creates no transport.
- The final device entry must report `eCapture` and a consistent [PKEY_AudioEndpoint_GUID](https://learn.microsoft.com/en-us/windows/win32/coreaudio/pkey-audioendpoint-guid). Raw, unsupported and ambiguous streams preserve the microphone input.
- Processing uses 32-bit float PCM at 44.1 or 48 kHz, mono or stereo. A USB endpoint’s advertised hardware format can differ from the audio engine’s processing format. Exclusive access, game noise suppression and live calls need separate validation.
- The service identity, active local console and user must be resolved before granting transport access. Failure leaves clips disabled. Named memory and WTS queries still need tests inside the protected host.

## Transport and stopping

Each stream receives 32 KiB. The first 128 bytes hold identity, timestamps, commands and counters. The remaining 4,080 stereo frames give 85 ms of lookahead at 48 kHz or about 92.5 ms at 44.1 kHz. Playback can start as soon as the command is published. Stop invalidates the command.

Up to four active streams on one endpoint can receive a clip. Each has its own buffer, counter and mixer. Extra streams and late arrivals get microphone input alone. Losing a receiver during a send cancels that send. There is no queue for future listeners.

Per-stream private processing state fits in one 4 KiB page. Transport memory is locked before processing. [APOProcess](https://learn.microsoft.com/en-us/windows/win32/api/audioenginebaseapo/nf-audioenginebaseapo-iaudioprocessingobjectrt-apoprocess) uses chunks of up to 240 frames and avoids allocation, blocking locks, file access, networking and decoding. A broken, starved or stale command is rejected until a new request arrives. The freshness timeout is 180 ms.

A stream reset advances its generation and invalidates any reservation made before decoding. The sender drops requests that cannot start in three seconds or receive an acknowledgment within 120 ms. With 10 ms blocks, the skew and playback drift limit is 65 ms. Larger blocks can allow up to 180 ms. After a stall, only a fresh user command can start playback.

Session lock, sleep and a Windows mute event end the send. A mute or zero-level event also cancels a pending request. Unmuting immediately does not revive it. These paths use simulated interruptions in tests. Hardware that replaces samples with zeros can look like a quiet room to the software. Use the game or microphone mute control for privacy.

## Verification boundary

The release app expects a service-owned `Global\MaysaPad.Mic.V2` transport. It checks ownership, version, stream freshness, sample rate, channel count and command identity. A registry entry alone cannot activate a send. Debug tests use `Local\MaysaPad.Lab.V2` in the test user’s session. The lab provides no separate application identity check between processes running as the same user.

Run from the project root in x64 PowerShell 7 with the C++ build tools installed.

```powershell
.\experimental\Test-Direct.ps1
.\experimental\native\core\Verify.ps1 -Asan
.\experimental\native\build.ps1 -Asan
```

The first command tests the app, DLL and receiver together. Optional switches add the following checks.

| Switch | Additional check |
| --- | --- |
| `-Stress` | 5,000 immediate start and stop pairs and 12 receiver restarts |
| `-LongClip` | One five-minute clip across three receivers at 5, 10 and 20 ms per block |
| `-Soak` | A 30-minute real-time run |
| `-CheckPackage` | [WDK package validation](../driver/README.md) |

Run the real-time checks on an idle desktop. A stalled test host can exceed the same freshness limits that intentionally stop playback after a disconnected stream. The other two commands create separate AddressSanitizer builds.

Before testing physical devices, review [Microsoft’s code-signing requirements](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/code-signing-reqs) and [APO compatibility guidance](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/windows-11-apis-for-audio-processing-objects). This lab does not establish real microphone compatibility.
