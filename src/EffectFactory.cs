using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace MagickaFix
{
    // Keep native effects and their pool inside the same version of D3DX.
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

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int CreatePool(out IntPtr pool);

        sealed class Provider
        {
            internal CreateEffect Effect;
            internal CreatePool Pool;
        }

        // Keep a single module reference for the process lifetime. Native clones
        // can outlive the template and still call into the same module.
        static Provider Bind(bool latest)
        {
            string library = latest ? "d3dx9_43.dll" : "d3dx9_42.dll";
            IntPtr module = LoadLibraryExW(Path.Combine(Environment.SystemDirectory, library),
                IntPtr.Zero, SearchSystem32);
            if (module == IntPtr.Zero) return null;
            IntPtr entry = GetProcAddress(module, "D3DXCreateEffectEx");
            IntPtr pool = GetProcAddress(module, "D3DXCreateEffectPool");
            if (entry != IntPtr.Zero && pool != IntPtr.Zero)
                return new Provider {
                    Effect = (CreateEffect)Marshal.GetDelegateForFunctionPointer(entry, typeof(CreateEffect)),
                    Pool = (CreatePool)Marshal.GetDelegateForFunctionPointer(pool, typeof(CreatePool))
                };
            FreeLibrary(module);
            return null;
        }

        static readonly FieldInfo DevicePointer = typeof(GraphicsDevice).GetField("pComPtr", Instance);
        static readonly FieldInfo CachedCode = typeof(Effect).GetField("pCachedEffectData", Instance);
        static readonly FieldInfo CachedOptions = typeof(Effect).GetField("_cachedOptions", Instance);
        static readonly MethodInfo Wrap = typeof(Effect).GetMethod("GetManagedObject", Static);
        static readonly FieldInfo CachedPool = typeof(Effect).GetField("pCachedPool", Instance);
        static readonly Provider Native = Resolve();

        static Provider Resolve()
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

        internal static IntPtr OpenPool()
        {
            IntPtr pool;
            if (Native == null || CachedPool == null || CachedPool.FieldType != typeof(EffectPool) ||
                Native.Pool(out pool) < 0) return IntPtr.Zero;
            return pool;
        }

        internal static byte[] Code(Effect original)
        {
            return (byte[])CachedCode.GetValue(original);
        }

        internal static Effect Pooled(GraphicsDevice device, byte[] code, IntPtr nativePool, EffectPool identity)
        {
            if (nativePool == IntPtr.Zero || identity == null || code == null || code.Length == 0) return null;
            return TryCreate(device, code, CompilerOptions.None, Native.Effect, nativePool, identity);
        }

        internal static Effect Create(GraphicsDevice device, byte[] code, CompilerOptions options, EffectPool pool)
        {
            return CreateWith(device, code, options, pool, Native);
        }

        static Effect CreateWith(GraphicsDevice device, byte[] code, CompilerOptions options, EffectPool pool,
                                 Provider provider)
        {
            if (pool == null && provider != null && device != null && !device.IsDisposed &&
                code != null && code.Length >= 4 && (code.Length & 3) == 0)
            {
                Effect template = TryCreate(device, code, options, provider.Effect, IntPtr.Zero, null);
                if (template != null) return template;
            }
            return new Effect(device, code, options, pool);
        }

        static unsafe Effect TryCreate(GraphicsDevice device, byte[] code, CompilerOptions options,
                                       CreateEffect factory, IntPtr nativePool, EffectPool identity)
        {
            // The device is borrowed from XNA. Only the newly created effect
            // transfers ownership to XNA's normal device resource manager.
            IntPtr handle = (IntPtr)Pointer.Unbox(DevicePointer.GetValue(device));
            if (handle == IntPtr.Zero) return null;
            IntPtr native;
            int hr = factory(handle, code, (uint)code.Length, IntPtr.Zero, IntPtr.Zero,
                IntPtr.Zero, (uint)options | LargeAddressAware, nativePool, out native, IntPtr.Zero);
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
                // XNA clones propagate this managed identity. Only nativePool
                // goes to D3DX. XNA keeps its own pool for legacy recreation.
                if (identity != null) CachedPool.SetValue(result, identity);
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
