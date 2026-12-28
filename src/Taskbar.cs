using System;
using System.Runtime.InteropServices;

namespace MagickaFix
{
    // Windows may display a generic group icon even when WM_GETICON returns
    // the right artwork. Scope the identity to this HWND, never a shortcut.
    internal static class Taskbar
    {
        private const string AppId = "Kozinas.MagickaFix.Steam42910";
        private const ushort VT_LPWSTR = 31;

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public Guid Format;
            public int Id;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropVariant
        {
            public ushort Type, Reserved1, Reserved2, Reserved3;
            public IntPtr Data, Extra;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out int count);
            void GetAt(int index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropVariant value);
            void SetValue(ref PropertyKey key, ref PropVariant value);
            void Commit();
        }

        [DllImport("shell32.dll", PreserveSig = false)]
        private static extern void SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        internal static bool SetIdentity(IntPtr window, bool enable)
        {
            IPropertyStore store = null;
            var value = new PropVariant();
            var current = new PropVariant();
            try
            {
                Guid iid = typeof(IPropertyStore).GUID;
                SHGetPropertyStoreForWindow(window, ref iid, out store);
                // PKEY_AppUserModel_ID. Preserve any identity supplied by another launcher.
                var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
                store.GetValue(ref key, out current);
                if (enable)
                {
                    if (current.Type != 0) return false;
                    value.Type = VT_LPWSTR;
                    value.Data = Marshal.StringToCoTaskMemUni(AppId);
                }
                else if (current.Type != VT_LPWSTR || Marshal.PtrToStringUni(current.Data) != AppId)
                    return false;

                // An empty PROPVARIANT clears the property before handle destruction.
                store.SetValue(ref key, ref value);
                store.Commit();
                return true;
            }
            catch (COMException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
            catch (ArgumentException) { return false; } // The HWND may already be invalid during shutdown.
            finally
            {
                PropVariantClear(ref current);
                PropVariantClear(ref value);
                if (store != null) Marshal.ReleaseComObject(store);
            }
        }
    }
}
