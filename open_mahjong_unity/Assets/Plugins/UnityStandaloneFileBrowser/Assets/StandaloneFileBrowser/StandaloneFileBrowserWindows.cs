#if UNITY_STANDALONE_WIN

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SFB {
    /// <summary>
    /// Native Win32 file/folder dialogs (comdlg32.dll / shell32.dll) so Windows builds
    /// work cleanly under both IL2CPP and Mono without System.Windows.Forms.dll.
    /// </summary>
    public class StandaloneFileBrowserWindows : IStandaloneFileBrowser {
        private const int OFN_OVERWRITEPROMPT = 0x00000002;
        private const int OFN_NOCHANGEDIR = 0x00000008;
        private const int OFN_ALLOWMULTISELECT = 0x00000200;
        private const int OFN_PATHMUSTEXIST = 0x00000800;
        private const int OFN_FILEMUSTEXIST = 0x00001000;
        private const int OFN_EXPLORER = 0x00080000;

        private const uint BIF_RETURNONLYFSDIRS = 0x00000001;
        private const uint BIF_NEWDIALOGSTYLE = 0x00000040;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OPENFILENAME {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string lpstrFilter;
            public string lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public string lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct BROWSEINFO {
            public IntPtr hwndOwner;
            public IntPtr pidlRoot;
            public IntPtr pszDisplayName;
            public string lpszTitle;
            public uint ulFlags;
            public IntPtr lpfn;
            public IntPtr lParam;
            public int iImage;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetSaveFileNameW(ref OPENFILENAME ofn);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHBrowseForFolderW(ref BROWSEINFO bi);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SHGetPathFromIDListW(IntPtr pidl, StringBuilder pszPath);

        [DllImport("ole32.dll")]
        private static extern void CoTaskMemFree(IntPtr pv);

        public string[] OpenFilePanel(string title, string directory, ExtensionFilter[] extensions, bool multiselect) {
            const int maxChars = 65536;
            IntPtr fileBuffer = Marshal.AllocHGlobal(maxChars * 2);
            try {
                ZeroBuffer(fileBuffer, maxChars * 2);

                var ofn = new OPENFILENAME {
                    lStructSize = Marshal.SizeOf<OPENFILENAME>(),
                    hwndOwner = GetActiveWindow(),
                    lpstrFilter = BuildWin32Filter(extensions),
                    nFilterIndex = 1,
                    lpstrFile = fileBuffer,
                    nMaxFile = maxChars,
                    lpstrInitialDir = NormalizeDirectory(directory),
                    lpstrTitle = title ?? string.Empty,
                    Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR
                          | (multiselect ? OFN_ALLOWMULTISELECT : 0)
                };

                if (!GetOpenFileNameW(ref ofn)) {
                    return Array.Empty<string>();
                }

                return ParseFileBuffer(fileBuffer, maxChars, multiselect);
            }
            finally {
                Marshal.FreeHGlobal(fileBuffer);
            }
        }

        public void OpenFilePanelAsync(string title, string directory, ExtensionFilter[] extensions, bool multiselect, Action<string[]> cb) {
            cb?.Invoke(OpenFilePanel(title, directory, extensions, multiselect));
        }

        public string[] OpenFolderPanel(string title, string directory, bool multiselect) {
            IntPtr displayName = Marshal.AllocHGlobal(520);
            IntPtr pidl = IntPtr.Zero;
            try {
                ZeroBuffer(displayName, 520);
                var bi = new BROWSEINFO {
                    hwndOwner = GetActiveWindow(),
                    pszDisplayName = displayName,
                    lpszTitle = title ?? string.Empty,
                    ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE
                };
                pidl = SHBrowseForFolderW(ref bi);
                if (pidl == IntPtr.Zero) {
                    return Array.Empty<string>();
                }
                var path = new StringBuilder(1024);
                return SHGetPathFromIDListW(pidl, path) && path.Length > 0
                    ? new[] { path.ToString() }
                    : Array.Empty<string>();
            }
            finally {
                if (pidl != IntPtr.Zero) CoTaskMemFree(pidl);
                Marshal.FreeHGlobal(displayName);
            }
        }

        public void OpenFolderPanelAsync(string title, string directory, bool multiselect, Action<string[]> cb) {
            cb?.Invoke(OpenFolderPanel(title, directory, multiselect));
        }

        public string SaveFilePanel(string title, string directory, string defaultName, ExtensionFilter[] extensions) {
            const int maxChars = 4096;
            IntPtr fileBuffer = Marshal.AllocHGlobal(maxChars * 2);
            try {
                ZeroBuffer(fileBuffer, maxChars * 2);
                if (!string.IsNullOrEmpty(defaultName)) {
                    byte[] nameBytes = Encoding.Unicode.GetBytes(defaultName);
                    int copyLen = Math.Min(nameBytes.Length, (maxChars - 1) * 2);
                    Marshal.Copy(nameBytes, 0, fileBuffer, copyLen);
                }

                string defaultExt = null;
                if (extensions != null && extensions.Length > 0 && extensions[0].Extensions != null && extensions[0].Extensions.Length > 0) {
                    string firstExt = extensions[0].Extensions[0];
                    if (!string.IsNullOrEmpty(firstExt) && firstExt != "*") {
                        defaultExt = firstExt.TrimStart('.');
                    }
                }

                var ofn = new OPENFILENAME {
                    lStructSize = Marshal.SizeOf<OPENFILENAME>(),
                    hwndOwner = GetActiveWindow(),
                    lpstrFilter = BuildWin32Filter(extensions),
                    nFilterIndex = 1,
                    lpstrFile = fileBuffer,
                    nMaxFile = maxChars,
                    lpstrInitialDir = NormalizeDirectory(directory),
                    lpstrTitle = title ?? string.Empty,
                    lpstrDefExt = defaultExt,
                    Flags = OFN_EXPLORER | OFN_PATHMUSTEXIST | OFN_OVERWRITEPROMPT | OFN_NOCHANGEDIR
                };

                if (!GetSaveFileNameW(ref ofn)) {
                    return string.Empty;
                }

                return Marshal.PtrToStringUni(fileBuffer) ?? string.Empty;
            }
            finally {
                Marshal.FreeHGlobal(fileBuffer);
            }
        }

        public void SaveFilePanelAsync(string title, string directory, string defaultName, ExtensionFilter[] extensions, Action<string> cb) {
            cb?.Invoke(SaveFilePanel(title, directory, defaultName, extensions));
        }

        private static string BuildWin32Filter(ExtensionFilter[] extensions) {
            if (extensions == null || extensions.Length == 0) {
                return "All Files (*.*)\0*.*\0\0";
            }

            var sb = new StringBuilder();
            foreach (var filter in extensions) {
                if (filter.Extensions == null || filter.Extensions.Length == 0) continue;
                var display = new List<string>();
                var patterns = new List<string>();
                foreach (var raw in filter.Extensions) {
                    string ext = string.IsNullOrWhiteSpace(raw) ? "*" : raw.Trim().TrimStart('.');
                    string pat = ext == "*" ? "*.*" : "*." + ext;
                    display.Add(pat);
                    patterns.Add(pat);
                }
                sb.Append(string.IsNullOrEmpty(filter.Name) ? "Files" : filter.Name);
                sb.Append(" (").Append(string.Join(", ", display)).Append(')');
                sb.Append('\0');
                sb.Append(string.Join(";", patterns));
                sb.Append('\0');
            }
            if (sb.Length == 0) {
                return "All Files (*.*)\0*.*\0\0";
            }
            sb.Append('\0');
            return sb.ToString();
        }

        private static string[] ParseFileBuffer(IntPtr buffer, int maxChars, bool multiselect) {
            if (!multiselect) {
                string single = Marshal.PtrToStringUni(buffer);
                return string.IsNullOrEmpty(single) ? Array.Empty<string>() : new[] { single };
            }

            var parts = new List<string>();
            int offset = 0;
            while (offset < maxChars) {
                string part = Marshal.PtrToStringUni(IntPtr.Add(buffer, offset * 2));
                if (string.IsNullOrEmpty(part)) break;
                parts.Add(part);
                offset += part.Length + 1;
            }

            if (parts.Count == 0) return Array.Empty<string>();
            if (parts.Count == 1) return new[] { parts[0] };

            string folder = parts[0];
            var result = new string[parts.Count - 1];
            for (int i = 1; i < parts.Count; i++) {
                result[i - 1] = Path.Combine(folder, parts[i]);
            }
            return result;
        }

        private static string NormalizeDirectory(string directory) {
            if (string.IsNullOrWhiteSpace(directory)) return null;
            try {
                string full = Path.GetFullPath(directory);
                return Directory.Exists(full) ? full : Path.GetDirectoryName(full);
            }
            catch {
                return null;
            }
        }

        private static void ZeroBuffer(IntPtr ptr, int byteCount) {
            byte[] zeros = new byte[Math.Min(byteCount, 4096)];
            int offset = 0;
            while (offset < byteCount) {
                int chunk = Math.Min(zeros.Length, byteCount - offset);
                Marshal.Copy(zeros, 0, IntPtr.Add(ptr, offset), chunk);
                offset += chunk;
            }
        }
    }
}

#endif
