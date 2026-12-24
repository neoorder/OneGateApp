#if IOS || MACCATALYST
using Foundation;
#endif

namespace NeoOrder.OneGate.Services.Messaging;

/// <summary>The installation's chat block list, shared with notification delivery before a wallet is open.</summary>
internal static class ChatBlockList
{
    const string FileName = "blocked-chat-accounts.txt";

    static string? GetDirectory()
    {
#if ANDROID
        return global::Android.App.Application.Context.NoBackupFilesDir?.AbsolutePath;
#else
        return FileSystem.AppDataDirectory;
#endif
    }

    internal static HashSet<string> Read(bool forUpdate = false)
    {
        var directory = GetDirectory();
        if (directory is null) return new(StringComparer.Ordinal);
        try { return new(File.ReadLines(Path.Combine(directory, FileName)), StringComparer.Ordinal); }
        catch (FileNotFoundException) { return new(StringComparer.Ordinal); }
        catch (DirectoryNotFoundException) { return new(StringComparer.Ordinal); }
        catch (Exception ex) when (!forUpdate && (ex is IOException or UnauthorizedAccessException))
        {
            // When the installation cannot read its list, ordinary notifications still need to arrive.
            System.Diagnostics.Debug.WriteLine($"[Chat] Block list unavailable: {ex.GetType().Name}.");
            return new(StringComparer.Ordinal);
        }
    }

    internal static bool Contains(string accountId) => Read().Contains(accountId);

    internal static void Write(HashSet<string> accounts)
    {
        string directory = GetDirectory() ?? throw new IOException("The local chat settings directory is unavailable.");
        string path = Path.Combine(directory, FileName);
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, string.Join('\n', accounts.Order(StringComparer.Ordinal)));
#if IOS || MACCATALYST
            using var url = NSUrl.FromFilename(temporary);
            using var excluded = NSNumber.FromBoolean(true);
            if (!url.SetResource(NSUrl.IsExcludedFromBackupKey, excluded, out _))
                throw new IOException("Could not exclude the chat block list from backups.");
#endif
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
