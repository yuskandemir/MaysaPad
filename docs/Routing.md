# Where the sound goes

[Overview](../README.md) · [User guide](UserGuide.txt)

**Preview** goes to your headphones or speakers. **Send** mixes the selected clip with your voice. To hear a local copy while sending, enable **Settings → Audio devices → Let me hear clips I send**.

![The tour highlights the Send and Stop controls](images/tour-07.png)

## Which end of the cable?

MaysaPad writes to **CABLE Input**. The other app listens to **CABLE Output**. Choose your usual headphones or speakers as the playback device so your desktop audio stays out of the call.

| Location | Select |
| --- | --- |
| MaysaPad → Microphone | Your physical microphone |
| MaysaPad → Virtual output | CABLE Input (VB-Audio Virtual Cable) |
| MaysaPad → Headphones or speakers | Your physical playback device |
| Windows → Playback and communications output | Headphones or speakers |
| Game, call or recorder → Microphone | Default, or CABLE Output if the app requires a specific input |

![Settings with a USB microphone and speakers, VB-CABLE selected and the English language menu](images/audio-devices.png)

### Try a local recording

1. Connect headphones and click **Start mixing**.
2. Start recording in Sound Recorder. Say a few words and click **Send**.
3. Stop the recording. Choose **Stop mixing** and listen back.

The **MIC** meter shows your microphone level. **MIX** shows what MaysaPad sends to the cable. A recording checks the whole path to the receiving app.

| Symptom | What to check |
| --- | --- |
| My voice comes through without the clip | The app may still have your physical microphone open. Choose Default or CABLE Output and rejoin the voice channel. |
| Only the clip comes through | Check the physical microphone, its gain and the mute control in MaysaPad. |
| Neither is audible | Confirm that the cable is installed and Windows has restarted. Check microphone access for desktop apps and your push-to-talk key. |
| Clips fade or cut out | Check noise suppression, voice activation thresholds and automatic gain in the receiving app. |
| I hear an echo | Use headphones. Turn off duplicate monitoring in the receiving app or in Windows. |
| A hotkey does nothing | Start mixing, close the editor, click outside search and check the keyboard icon for conflicts or manual pause. |
| I lose my mic after closing MaysaPad | Check Windows recording and communications defaults. An earlier manual selection of CABLE Output can remain in place. |

## Automatic switching

After the audio path is ready, MaysaPad asks Windows to switch the console, multimedia and communications recording roles to the standard cable. The switch uses an undocumented Windows policy interface that can be refused. If an app ignores Windows defaults, choose **CABLE Output** in that app.

To manage the recording input yourself, clear **Switch audio devices automatically** under **Settings → Hotkeys and behavior** and click **Save**.

![Hotkeys and behavior showing both stop shortcuts and automatic device switching](images/automatic-audio.png)

## When you finish

- **Stop** ends the current clip. You can keep talking.
- **Microphone** mutes your voice in the mix. Clips can still be sent.
- **Stop mixing** restores the inputs MaysaPad changed. A newer manual device selection takes priority. Your physical mic can become audible immediately.
- **Keep running** leaves the mix active in the system tray. Right-click the tray icon and choose **Quit MaysaPad** to exit fully.

All apps listening to the same cable can receive the mix. Another program can also write audio to that cable. For silence, mute your microphone or mute the receiving application.

A local recovery file under `%LOCALAPPDATA%\MaysaPad` holds device identifiers for interrupted changes. It contains no audio. Keep that directory private. Uninstalling MaysaPad leaves the library and the separate VB-CABLE driver in place.
