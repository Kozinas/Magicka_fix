using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace MagickaFix
{
    // The renderer shares lighting, time and camera values through one pool.
    // Never pass its original XNA native pointer into a different DirectX DLL.
    internal sealed class RendererEffects
    {
        // All 24 PolygonHead bytecode variants that can use the global pool.
        // Fade and cross-fade always pass null. Game.LoadContent also registers
        // the XNAnimation character shader with the renderer.
        static readonly string[] Names = {
            "DummyEffect", "RenderDeferredEffectWVT", "RenderDeferredEffectWOVT",
            "RenderDeferredLiquidEffect", "LavaEffect", "SkinnedModelDeferredEffect",
            "SkinnedModelDeferredNormalMappedEffect", "BasicPostProcessingEffect",
            "FilterEffect", "RestoreDepthEffect", "DeferredShadingEffect", "BloomEffect",
            "DirectionalLightEffect", "ClearEffect", "SkyMapEffect", "SpotLightEffect",
            "PointLightEffect", "BatchedPointLightEffect", "HardwareInstancedProjectionEffect",
            "ProjectionEffect", "ParticleEffect", "GUIBasicEffect", "FogEffect", "AdditiveEffect"
        };

        static readonly Dictionary<EffectPool, RendererEffects> Groups =
            new Dictionary<EffectPool, RendererEffects>();
        readonly Dictionary<byte[], Effect> templates = new Dictionary<byte[], Effect>();
        readonly GraphicsDevice device;
        readonly EffectPool identity;
        IntPtr native;

        RendererEffects(GraphicsDevice graphics, EffectPool pool)
        {
            device = graphics;
            identity = pool;
        }

        bool Add(string typeName)
        {
            Type type = Type.GetType(typeName, false);
            if (type == null) return false;
            var field = type.GetField("CODE", BindingFlags.Static | BindingFlags.Public);
            byte[] code = field == null ? null : field.GetValue(null) as byte[];
            if (code == null || templates.ContainsKey(code)) return false;
            Effect effect = EffectFactory.Pooled(device, code, native, identity);
            if (effect == null) return false;
            templates.Add(code, effect);
            return effect.Parameters.Count > 0 && effect.Techniques.Count > 0;
        }

        bool Prepare()
        {
            native = EffectFactory.OpenPool();
            if (native == IntPtr.Zero) return false;
            foreach (string name in Names)
                if (!Add("PolygonHead.Effects." + name + "Code, PolygonHead")) return false;
            return Add("XNAnimation.Effects.SkinnedModelBasicEffectCode, XNAnimation");
        }

        internal static void Register(GraphicsDevice device, EffectPool pool)
        {
            // Called once immediately after the game creates its global pool.
            // Publish only a complete set. Otherwise GetTemplate uses XNA for
            // the entire pool, including the dummy recreated on device reset.
            lock (Groups)
            {
                if (Groups.ContainsKey(pool)) return;
                var group = new RendererEffects(device, pool);
                bool ready = false;
                try { ready = group.Prepare(); }
                // XNA can reject a parameter or technique while wrapping a
                // native effect. Release the partial set before using XNA.
                catch (TargetInvocationException ex)
                {
                    if (!(ex.InnerException is InvalidOperationException) &&
                        !(ex.InnerException is NotSupportedException)) throw;
                }
                catch (InvalidOperationException) { }
                catch (NotSupportedException) { }
                finally { if (!ready) group.Clear(); }
                if (!ready) return;
                Groups.Add(pool, group);
                device.Disposing += group.Release;
                pool.Disposing += group.Release;
            }
        }

        internal static Effect Find(GraphicsDevice device, EffectPool pool, byte[] code)
        {
            if (pool == null || code == null) return null;
            lock (Groups)
            {
                RendererEffects group;
                Effect template;
                return Groups.TryGetValue(pool, out group) && group.device == device &&
                    group.templates.TryGetValue(code, out template) ? template : null;
            }
        }

        void Clear()
        {
            foreach (Effect effect in templates.Values) effect.Dispose();
            templates.Clear();
            if (native != IntPtr.Zero) Marshal.Release(native);
            native = IntPtr.Zero;
        }

        void Release(object sender, EventArgs args)
        {
            lock (Groups)
            {
                if (!Groups.Remove(identity)) return;
                device.Disposing -= Release;
                identity.Disposing -= Release;
                Clear();
            }
        }
    }
}
