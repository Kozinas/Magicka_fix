using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace MagickaFix
{
    // This is the game's local content pool. The renderer's global light
    // and material pool has a different identity managed by RendererEffects.
    internal sealed class ContentEffects
    {
        static readonly string[] Names = {
            "DummyEffect", "Mist", "RainSplashEffect", "InvisibilityEffect", "TextBoxEffect",
            "FlashEffect", "ChasmEffect", "RadialBlur", "EntangleEffect", "NormalDistortionEffect",
            "ForceFieldEffect", "BuffEffect", "GUIHardwareInstancing", "DecalHardwareInstancingEffect",
            "CapsuleLight", "SkinnedModelSkeletonEffect", "ShieldEffect", "NotifierButtonEffect",
            "SkinnedShieldEffect", "PieEffect", "SaturationEffect", "SwayEffect", "SpellWheel",
            "ArcaneEffect", "VortexEffect"
        };

        static readonly Dictionary<GraphicsDevice, ContentEffects> Groups =
            new Dictionary<GraphicsDevice, ContentEffects>();
        readonly Dictionary<string, Effect> shaders =
            new Dictionary<string, Effect>(StringComparer.OrdinalIgnoreCase);
        GraphicsDevice device;
        EffectPool identity;
        IntPtr pool;
        byte[] skinnedCode;
        Effect skinned;

        // Stage the entire group before the first caller can use it. A partial
        // switch would separate characters from the renderer's camera updates.
        bool Prepare(ContentManager content)
        {
            pool = EffectFactory.OpenPool();
            if (pool == IntPtr.Zero) return false;
            var type = Type.GetType("XNAnimation.Effects.SkinnedModelBasicEffectCode, XNAnimation", false);
            if (type == null) return false;
            var code = type.GetField("CODE", BindingFlags.Static | BindingFlags.Public);
            if (code == null || !(code.GetValue(null) is byte[])) return false;
            skinnedCode = (byte[])code.GetValue(null);

            // XNA handles compressed content and platform-specific XNB formats.
            // Release the temporary effects after copying the original bytecode.
            using (var reader = new ContentManager(content.ServiceProvider, content.RootDirectory))
            {
                foreach (string name in Names)
                {
                    string key = "Shaders/" + name;
                    Effect source = reader.Load<Effect>(key);
                    if (identity == null) identity = source.EffectPool;
                    if (identity == null || identity != source.EffectPool || source.GraphicsDevice != device)
                        return false;
                    Effect next = EffectFactory.Pooled(device, EffectFactory.Code(source), pool, identity);
                    if (next == null) return false;
                    shaders.Add(key, next);
                    if (next.Parameters.Count != source.Parameters.Count ||
                        next.Techniques.Count != source.Techniques.Count) return false;
                    foreach (EffectParameter p in source.Parameters)
                        if (next.Parameters[p.Name] == null) return false;
                    foreach (EffectTechnique t in source.Techniques)
                        if (next.Techniques[t.Name] == null) return false;
                }
            }
            // Game.LoadContent gives this same pool to XNAnimation.
            skinned = EffectFactory.Pooled(device, skinnedCode, pool, identity);
            return skinned != null;
        }

        void Clear()
        {
            if (skinned != null) skinned.Dispose();
            skinned = null;
            foreach (Effect effect in shaders.Values) effect.Dispose();
            shaders.Clear();
            if (pool != IntPtr.Zero) Marshal.Release(pool);
            pool = IntPtr.Zero;
            identity = null;
        }

        void Release(object sender, EventArgs args)
        {
            lock (Groups)
            {
                if (!Groups.Remove(device)) return;
                device.Disposing -= Release;
                if (identity != null) identity.Disposing -= Release;
                Clear();
            }
        }

        internal static Effect Load(ContentManager content, string name)
        {
            var service = content.ServiceProvider.GetService(typeof(IGraphicsDeviceService)) as IGraphicsDeviceService;
            var graphics = service == null ? null : service.GraphicsDevice;
            if (graphics != null && !graphics.IsDisposed)
            {
                lock (Groups)
                {
                    ContentEffects group;
                    if (!Groups.TryGetValue(graphics, out group))
                    {
                        group = new ContentEffects();
                        group.device = graphics;
                        bool ready = false;
                        try { ready = group.Prepare(content); }
                        catch (ContentLoadException) { }
                        finally { if (!ready) group.Clear(); }
                        // Cache the fallback decision too, including after a
                        // missing or unsupported shader in the preflight.
                        Groups.Add(graphics, group);
                        graphics.Disposing += group.Release;
                        if (ready) group.identity.Disposing += group.Release;
                    }
                    Effect source;
                    if (group.shaders.TryGetValue(name, out source)) return source;
                }
            }
            return content.Load<Effect>(name);
        }

        internal static Effect Find(GraphicsDevice device, EffectPool pool, byte[] code)
        {
            if (pool == null) return null;
            lock (Groups)
            {
                ContentEffects group;
                if (!Groups.TryGetValue(device, out group) || group.identity != pool) return null;
                if (code == null) return group.shaders["Shaders/DummyEffect"];
                return ReferenceEquals(code, group.skinnedCode) ? group.skinned : null;
            }
        }
    }
}
