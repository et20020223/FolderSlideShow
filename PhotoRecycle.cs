using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FolderSlideShow
{
    internal static class PhotoRecycle
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileOperation
        {
            public IntPtr Owner;
            public uint Function;
            public IntPtr From, To;
            public ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
            public IntPtr Mappings, Title;
        }

        [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", ExactSpelling = true)]
        private static extern int SHFileOperation(ref FileOperation operation);

        internal static bool Send(IntPtr owner, string path)
        {
            path = Path.GetFullPath(path);
            if (!Library.Photos.Contains(Path.GetExtension(path)) || !File.Exists(path))
                throw new IOException("找不到要刪除的照片。");
            // A single fully qualified file in the shell's double-NUL terminated list.
            IntPtr source = Marshal.StringToHGlobalUni(path + "\0");
            try
            {
                const ushort allowUndo = 0x40, noConfirmation = 0x10, warnBeforePermanentDelete = 0x4000;
                FileOperation operation = new FileOperation { Owner = owner, Function = 3, From = source,
                    Flags = allowUndo | noConfirmation | warnBeforePermanentDelete };
                int result = SHFileOperation(ref operation);
                if (operation.Aborted) return false;
                if (result != 0) throw new IOException("Windows 無法刪除這張照片（0x" + result.ToString("X") + "）。");
                return true;
            }
            finally { Marshal.FreeHGlobal(source); }
        }
    }
}
