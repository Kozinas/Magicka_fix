using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace MagickaFix
{
    // XNA 3.1 creates its effects with D3DX9_31. A separate, address-aware
    // template is safe only when no native effect pool has to be shared.
    internal static class EffectFactory
    {
        const uint LargeAddressAware = 1u << 17;
        const uint SearchSystem32 = 0x800;
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll")]
        static extern bool FreeLibrary(IntPtr module);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int CreateEffect(IntPtr device, [In] byte[] code, uint length,
            IntPtr defines, IntPtr include, IntPtr skip, uint flags, IntPtr pool,
            out IntPtr effect, IntPtr errors);

        // Keep a single module reference for the process lifetime. Native clones
        // can outlive the template and still call into the same module.
        static CreateEffect Bind(bool latest)
        {
            string library = latest ? "d3dx9_43.dll" : "d3dx9_42.dll";
            IntPtr module = LoadLibraryExW(Path.Combine(Environment.SystemDirectory, library),
                IntPtr.Zero, SearchSystem32);
            if (module == IntPtr.Zero) return null;
            IntPtr entry = GetProcAddress(module, "D3DXCreateEffectEx");
            if (entry != IntPtr.Zero)
                return (CreateEffect)Marshal.GetDelegateForFunctionPointer(entry, typeof(CreateEffect));
            FreeLibrary(module);
            return null;
        }

        static readonly FieldInfo DevicePointer = typeof(GraphicsDevice).GetField("pComPtr", Instance);
        static readonly FieldInfo CachedCode = typeof(Effect).GetField("pCachedEffectData", Instance);
        static readonly FieldInfo CachedOptions = typeof(Effect).GetField("_cachedOptions", Instance);
        static readonly MethodInfo Wrap = typeof(Effect).GetMethod("GetManagedObject", Static);
        static readonly CreateEffect CreateNative = Resolve();

        static CreateEffect Resolve()
        {
            if (IntPtr.Size != 4 || typeof(Effect).Assembly.GetName().Version != new Version(3, 1, 0, 0) ||
                DevicePointer == null || DevicePointer.FieldType.Name != "IDirect3DDevice9*" ||
                CachedCode == null || CachedCode.FieldType != typeof(byte[]) ||
                CachedOptions == null || CachedOptions.FieldType != typeof(CompilerOptions) ||
                Wrap == null || Wrap.ReturnType != typeof(Effect)) return null;
            var args = Wrap.GetParameters();
            if (args.Length != 3 || args[0].ParameterType.Name != "ID3DXEffect*" ||
                args[1].ParameterType != typeof(GraphicsDevice) || args[2].ParameterType != typeof(uint))
                return null;
            return Bind(true) ?? Bind(false);
        }

        internal static Effect Create(GraphicsDevice device, byte[] code, CompilerOptions options, EffectPool pool)
        {
            return CreateWith(device, code, options, pool, CreateNative);
        }

        static Effect CreateWith(GraphicsDevice device, byte[] code, CompilerOptions options, EffectPool pool,
                                 CreateEffect factory)
        {
            if (pool == null && factory != null && device != null && !device.IsDisposed &&
                code != null && code.Length >= 4 && (code.Length & 3) == 0)
            {
                Effect template = TryCreate(device, code, options, factory);
                if (template != null) return template;
            }
            return new Effect(device, code, options, pool);
        }

        static unsafe Effect TryCreate(GraphicsDevice device, byte[] code, CompilerOptions options,
                                       CreateEffect factory)
        {
            // The device is borrowed from XNA. Only the newly created effect
            // transfers ownership to XNA's normal device resource manager.
            IntPtr handle = (IntPtr)Pointer.Unbox(DevicePointer.GetValue(device));
            if (handle == IntPtr.Zero) return null;
            IntPtr native;
            int hr = factory(handle, code, (uint)code.Length, IntPtr.Zero, IntPtr.Zero,
                IntPtr.Zero, (uint)options | LargeAddressAware, IntPtr.Zero, out native, IntPtr.Zero);
            GC.KeepAlive(device);
            if (hr < 0 || native == IntPtr.Zero) return null;

            Effect result;
            try
            {
                result = (Effect)Wrap.Invoke(null, new object[] { native, device, 0U });
            }
            catch
            {
                Marshal.Release(native);
                throw;
            }
            // GetManagedObject registers the COM reference. Preserve the same
            // recreation data that CreateEffectFromCode records for device loss.
            try
            {
                CachedCode.SetValue(result, code);
                CachedOptions.SetValue(result, options);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
    }
}
