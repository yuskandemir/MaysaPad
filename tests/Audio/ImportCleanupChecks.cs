namespace MaysaPad;

internal static partial class Verification
{
    static async Task CheckImportCleanup(string parent)
    {
        string folder = Directory.CreateDirectory(Path.Combine(parent, "Import cleanup")).FullName;
        string input = Path.Combine(folder, ".import-test.m4a");
        string pcm = Path.Combine(folder, ".import-test.out.wav");
        string unrelated = Path.Combine(folder, ".import-unrelated.wav");
        File.WriteAllText(unrelated, "keep");

        foreach (string locked in new[] { input, pcm })
        {
            File.WriteAllText(input, "snapshot");
            File.WriteAllText(pcm, "output");
            Task cleanup;
            using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                cleanup = Library.CleanupImportAsync(input, pcm);
                Assert(!cleanup.IsCompleted, "Wait for a snapshot held open by the decoder");
                Assert(!File.Exists(locked == input ? pcm : input), "A locked file must not block its sibling");
            }
            await cleanup;
            Assert(!File.Exists(input) && !File.Exists(pcm), "Cleanup finishes before returning");
        }

        // A permanently held handle must still surface an error to the caller.
        File.WriteAllText(input, "busy");
        File.WriteAllText(pcm, "output");
        using (File.Open(input, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try
            {
                await Library.CleanupImportAsync(input, pcm).WaitAsync(TimeSpan.FromSeconds(5));
                throw new Exception("Persistent sharing violation was swallowed");
            }
            catch (IOException ex) when (ex.HResult == unchecked((int)0x80070020)) { }
            Assert(!File.Exists(pcm), "The second file is removed even on permanent failure");
        }

        await Library.CleanupImportAsync(input, pcm);
        await Library.CleanupImportAsync(input, pcm);
        Assert(!File.Exists(input) && File.ReadAllText(unrelated) == "keep",
            "Repeated cleanup only touches the two snapshots it owns");
        Report("PASS import cleanup under temporary and persistent sharing violations, missing files and unrelated imports");
    }
}
