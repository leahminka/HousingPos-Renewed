using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace HousingPos
{
    // Minimal Windows clipboard implementation without bringing in WinForms/WPF.
    public static class Win32Clipboard
    {
        public static bool CopyTextToClipboard(string str)
        {
            if (str == null)
                throw new ArgumentNullException(nameof(str));

            if (!OpenClipboard(Process.GetCurrentProcess().MainWindowHandle))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not open the clipboard. Another application may be using it.");

            IntPtr memory = IntPtr.Zero;
            bool clipboardOwnsMemory = false;
            try
            {
                byte[] bytes = Encoding.Unicode.GetBytes(str + "\0");
                memory = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, new UIntPtr((uint)bytes.Length));
                if (memory == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not allocate memory for the clipboard text.");

                IntPtr lockedMemory = GlobalLock(memory);
                if (lockedMemory == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not lock memory for the clipboard text.");

                try
                {
                    Marshal.Copy(bytes, 0, lockedMemory, bytes.Length);
                }
                finally
                {
                    GlobalUnlock(memory);
                }

                if (!EmptyClipboard())
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not clear the clipboard.");

                IntPtr result = SetClipboardData(CF_UNICODETEXT, memory);
                if (result == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not place the exported text on the clipboard.");

                // Ownership transfers to the system only after SetClipboardData succeeds.
                clipboardOwnsMemory = true;
                return true;
            }
            finally
            {
                if (memory != IntPtr.Zero && !clipboardOwnsMemory)
                    GlobalFree(memory);
                CloseClipboard();
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(UInt32 uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(UInt32 uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseClipboard();

        private const UInt32 CF_UNICODETEXT = 13u;
        private const UInt32 GMEM_MOVEABLE = 0x2u;
        private const UInt32 GMEM_ZEROINIT = 0x40u;
    }
}