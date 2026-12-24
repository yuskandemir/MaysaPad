# Microphone mixer

[MixCore.h](MixCore.h) is a standalone C++20 mixer. Create one `maysa::MixCore` instance per capture stream. Only one audio thread may use an instance at a time.

## Integration

- Call `Reset(rate, channels)` at initial connection, whenever the format changes and at the start of each clip. Reuse the instance for successive audio blocks.
- `Process` counts frames. Microphone input and output must use 32-bit float PCM, mono or stereo, at 44.1 or 48 kHz. They can share the same address. Otherwise the buffers must be disjoint.
- Provide the clip in a separate interleaved stereo buffer. The sender resamples it to the capture rate and prepares its onset and release. The caller validates buffer lengths and access.
- `micSilent` indicates a silent microphone buffer. An authorized clip can still play in a silent block. The caller must stop supplying clips on mute, loss of access, stop or disconnection.
- Clip gain ranges from 0 to 1.5. Live changes take about 3 ms. A zero, negative or invalid gain cuts the clip immediately. When a clip ends within a block, remaining microphone samples pass through unchanged.
- Device access, preview, decoding, recording and interprocess transport belong outside this core.

## Offline verification

Use Windows x64 with Visual Studio 2022 C++ Build Tools and a Windows SDK. Run from the repository root.

```powershell
.\experimental\native\core\Verify.ps1 -Asan
```

[Verify.ps1](Verify.ps1) checks that the audio functions stay in the `RT_CODE` section and introduce no external calls. It then runs [numeric checks](tests/MixCoreTests.cpp) and an accelerated 30-minute workload per rate and channel layout. The optional `-Asan` pass repeats the numeric tests under AddressSanitizer.

Logs and binaries go under `.tooling\qa5\core`. These tests use synthetic buffers. Block timings measure only the mixer. Measure the Windows audio path, physical microphone and time from key press to audible output separately.
