using System;
using System.IO;

namespace ChemCalculationAndManagementApp.Services.Llm.Models
{
    /// <summary>
    /// Free-space probe for the volume that holds app data.
    ///
    /// MAUI has no cross-platform API for this, so it is a small platform switch. Returning
    /// <see cref="Unknown"/> rather than throwing is deliberate: a failed disk check must not
    /// block a download that would otherwise have worked — it should only downgrade the
    /// pre-flight check from authoritative to advisory.
    /// </summary>
    public static class StorageSpace
    {
        public const long Unknown = -1;

        /// <summary>Free bytes, or <see cref="Unknown"/> if the platform probe failed.</summary>
        public static long GetAvailableFreeBytes(string path)
        {
            try
            {
#if ANDROID
                // StatFs on the app's private data directory. The *Bytes accessors are already
                // long: Java's getAvailableBytes()/getFreeBytes()/getTotalBytes() never had a
                // deprecated int form, so the binding exposes them directly with no *Long
                // variant. (Only the *Blocks members needed one, hence AvailableBlocksLong.)
                var stat = new Android.OS.StatFs(path);
                return stat.AvailableBytes;
#elif WINDOWS
                var root = Path.GetPathRoot(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root))
                {
                    return Unknown;
                }
                return new DriveInfo(root).AvailableFreeSpace;
#else
                return Unknown;
#endif
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[StorageSpace] Free-space probe failed for '{path}': {ex.Message}");
                return Unknown;
            }
        }

        /// <summary>
        /// Whether the pre-flight check should block. Unknown free space never blocks.
        /// </summary>
        public static bool HasRoomFor(string path, long requiredBytes)
        {
            var free = GetAvailableFreeBytes(path);
            if (free == Unknown)
            {
                return true;
            }
            return free >= requiredBytes;
        }
    }
}
