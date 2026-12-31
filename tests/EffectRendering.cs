using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Content;
using MagickaFix;

class EffectRendering
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
    static readonly Type Factory = typeof(Runtime).Assembly.GetType("MagickaFix.EffectFactory", true);

    sealed class Copy : Effect
    {
        internal Copy(GraphicsDevice device, Effect source) : base(device, source) { }
    }

    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    static unsafe string Provider(Effect effect)
    {
        object value = typeof(Effect).GetField("pComPtr", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(effect);
        IntPtr table = Marshal.ReadIntPtr((IntPtr)Pointer.Unbox(value));
        uint address = unchecked((uint)table.ToInt32());
        using (var process = Process.GetCurrentProcess())
        foreach (ProcessModule module in process.Modules)
        {
            uint offset = unchecked(address - (uint)module.BaseAddress.ToInt32());
            if (offset < module.ModuleMemorySize) return module.ModuleName.ToLowerInvariant();
        }
        throw new Exception("Effect provider unknown");
    }

    static Color Draw(GraphicsDevice device, Effect effect)
    {
        var vertices = new VertexPositionColor[] {
            new VertexPositionColor(new Vector3(-1, -1, 0), Color.White),
            new VertexPositionColor(new Vector3(-1,  1, 0), Color.White),
            new VertexPositionColor(new Vector3( 1, -1, 0), Color.White),
            new VertexPositionColor(new Vector3( 1,  1, 0), Color.White)
        };
        using (var target = new RenderTarget2D(device, 16, 16, 1, SurfaceFormat.Color))
        using (var decl = new VertexDeclaration(device, VertexPositionColor.VertexElements))
        {
            device.SetRenderTarget(0, target);
            device.Clear(Color.Black);
            device.VertexDeclaration = decl;
            device.RenderState.CullMode = CullMode.None;
            effect.CurrentTechnique = effect.Techniques["Main"];
            effect.Begin();
            EffectPass pass = effect.CurrentTechnique.Passes[0];
            pass.Begin();
            device.DrawUserPrimitives<VertexPositionColor>(PrimitiveType.TriangleStrip, vertices, 0, 2);
            pass.End();
            effect.End();
            device.SetRenderTarget(0, (RenderTarget2D)null);
            var pixels = new Color[16 * 16];
            target.GetTexture().GetData<Color>(pixels);
            return pixels[8 * 16 + 8];
        }
    }

    static void Verify(GraphicsDevice device, Effect template, string provider)
    {
        Check(Provider(template) == provider, "Template provider mismatch " + Provider(template));
        using (var a = new Copy(device, template))
        using (var b = new Copy(device, template))
        {
            Check(Provider(a) == provider && a.EffectPool == null, "Unexpected clone provider or pool");
            a.Parameters["Tint"].SetValue(new Vector4(1, 0, 0, 1));
            b.Parameters["Tint"].SetValue(new Vector4(0, 1, 0, 1));
            Check(Draw(device, a).R == 255 && Draw(device, b).R == 0, "Wrong colors");
            device.Reset();
            Check(Draw(device, b).G == 255 && Draw(device, a).G == 0, "Wrong colors after reset");
            a.Dispose();
            Check(Draw(device, b).G == 255, "Disposal changed the other effect");
        }
        Console.WriteLine("Draw, clone independence and reset OK on " + provider);
    }


    // The first Battlefield scene references these through character attachments.
    // Independent content managers keep all 136 copies alive for this check.
    sealed class Services : IServiceProvider
    {
        public GraphicsDeviceManager Manager;
        public object GetService(Type type) { return type.IsInstanceOfType(Manager) ? Manager : null; }
    }

    static void Equipment(GraphicsDevice device, string game, string provider)
    {
        string[] models = {
            "soldier_sword_0", "soldier_shield_0", "soldier_axe_0", "scholar_flute_0",
            "soldier_spear_0", "orc_bigsword_0", "orc_sword_1", "goblin_combatknife_0",
            "goblin_arrow_0", "goblin_bow_0", "troll_shell_0", "troll_mortar_0",
            "warlock_staff_0", "orc_shield_0", "orc_sidearm_0", "khan_blade_0", "orc_poison_globe_0"
        };
        var services = new Services();
        services.Manager = (GraphicsDeviceManager)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(GraphicsDeviceManager));
        GC.SuppressFinalize(services.Manager);
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(GraphicsDeviceManager).GetField("device", fields).SetValue(services.Manager, device);
        Type render = Assembly.LoadFrom(Path.GetFullPath("PolygonHead.dll")).GetType("PolygonHead.RenderManager", true);
        object singleton = render.GetProperty("Instance").GetValue(null, null);
        render.GetField("mDevice", fields).SetValue(singleton, device);

        var owners = new ContentManager[8];
        var effects = new System.Collections.Generic.List<Effect>();
        try
        {
            for (int i = 0; i < owners.Length; i++)
            {
                var content = owners[i] = new ContentManager(services, Path.Combine(game, "Content"));
                foreach (string name in models)
                {
                    Model model = content.Load<Model>(@"models\items_npc\" + name);
                    Effect effect = model.Meshes[0].Effects[0];
                    Check(effect.GetType().Name == "RenderDeferredEffect" && !effect.IsDisposed &&
                          !effects.Contains(effect) && effect.Techniques.Count > 0, "Invalid effect on " + name);
                    if (i == 0) Check(Provider(effect) == provider, "Wrong equipment provider for " + name);
                    effects.Add(effect);
                }
            }
            device.Reset();
            owners[0].Unload();
            for (int i = 0; i < effects.Count; i++)
            {
                var effect = effects[i];
                Check(effect.IsDisposed == (i < models.Length), "Equipment disposal mismatch");
                if (!effect.IsDisposed)
                    Check(effect.Parameters["World"] != null && effect.Techniques.Count > 0,
                          "Equipment lost its parameters after reset");
            }
        }
        finally
        {
            foreach (var owner in owners) if (owner != null) owner.Dispose();
        }
        foreach (Effect effect in effects) Check(effect.IsDisposed, "Retained equipment effect");
        Console.WriteLine("Equipment OK, {0} simultaneous effects and separate unloads", effects.Count);
    }


    static Services ShaderServices(GraphicsDevice device)
    {
        var services = new Services();
        services.Manager = (GraphicsDeviceManager)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(GraphicsDeviceManager));
        GC.SuppressFinalize(services.Manager);
        typeof(GraphicsDeviceManager).GetField("device", BindingFlags.NonPublic | BindingFlags.Instance)
            .SetValue(services.Manager, device);
        return services;
    }

    static Effect NewEffect(Type type, GraphicsDevice device, object source)
    {
        return (Effect)Activator.CreateInstance(type, BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance, null, new object[] { device, source }, null);
    }

    static void Camera(Effect dummy, Effect a, Effect b, int step)
    {
        foreach (string name in new[] { "View", "Projection", "ViewProjection" })
        {
            Matrix m = Matrix.CreateTranslation(step, name.Length, step * 3);
            dummy.GetType().GetProperty(name).SetValue(dummy, m, null);
            Check(a.Parameters[name].GetValueMatrix() == m && b.Parameters[name].GetValueMatrix() == m,
                "Lost shared " + name);
        }
    }

    static Effect ShaderCopies(GraphicsDevice device, string root, string expected)
    {
        var game = Assembly.LoadFrom(Path.GetFullPath("Magicka.exe"));
        var render = Assembly.LoadFrom(Path.GetFullPath("PolygonHead.dll"));
        var animation = Assembly.LoadFrom(Path.GetFullPath("XNAnimation.dll"));
        var dummy = render.GetType("PolygonHead.Effects.DummyEffect", true);
        var reset = render.GetType("PolygonHead.RenderManager", true).GetMethod("MagickaFixLocalDummy", Hidden);
        var invisibility = game.GetType("Magicka.Graphics.Effects.InvisibilityEffect", true);
        var gui = game.GetType("Magicka.Graphics.Effects.GUIHardwareInstancingEffect", true);
        var skinned = animation.GetType("XNAnimation.Effects.SkinnedModelBasicEffect", true);
        var services = ShaderServices(device);
        using (var content = new ContentManager(services, Path.Combine(root, "Content")))
        {
            var source = Runtime.LoadShader(content, "Shaders/DummyEffect");
            var pool = source.EffectPool;
            Check(pool != null && Provider(source) == expected, "Missing camera pool");
            using (var camera = NewEffect(dummy, device, source))
            using (var a = NewEffect(invisibility, device, content))
            using (var b = NewEffect(invisibility, device, content))
            using (var bars = NewEffect(gui, device, content))
            using (var skin = NewEffect(skinned, device, pool))
            {
                foreach (var e in new[] { camera, a, b, bars, skin })
                    Check(e.EffectPool == pool && Provider(e) == expected, "Different pool for " + e.GetType());
                Check(bars.Techniques["Healthbars"] != null && bars.Parameters["WorldPositions"] != null,
                    "Missing health bar parameters");
                Camera(camera, a, b, 1);
                a.Parameters["Bloat"].SetValue(0.25f);
                b.Parameters["Bloat"].SetValue(0.75f);
                Check(a.Parameters["Bloat"].GetValueSingle() == 0.25f, "Shared local effect parameter");
                device.Reset();
                using (var replacement = (Effect)reset.Invoke(null, new object[] { device, pool }))
                {
                    Check(Provider(replacement) == expected, "Reset changed the camera provider");
                    Camera(replacement, a, b, 2);
                    if (expected != "d3dx9_31.dll")
                    {
                        content.Unload();
                        Check(!source.IsDisposed, "Content unload disposed an active camera");
                        Camera(replacement, a, b, 3);
                    }
                }
                Console.WriteLine("Camera, NPCs, health bars, skinned characters and reset OK on " + expected);
            }
            return source;
        }
    }

    static Effect Renderer(GraphicsDevice device, string expected)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var assembly = Assembly.LoadFrom(Path.GetFullPath("PolygonHead.dll"));
        var renderer = assembly.GetType("PolygonHead.RenderManager", true);
        object manager = renderer.GetProperty("Instance").GetValue(null, null);
        renderer.GetMethod("Initialize", instance).Invoke(manager, new object[] { device });
        var field = renderer.GetField("mGlobalDummy", instance);
        var camera = (Effect)field.GetValue(manager);
        var pool = camera.EffectPool;
        Check(pool != null && Provider(camera) == expected, "Renderer pool unavailable");

        int checkedTypes = 0;
        using (var reference = new EffectPool())
        using (var original = NewEffect(camera.GetType(), device, reference))
        foreach (Type t in assembly.GetTypes())
        {
            if (t.Namespace != "PolygonHead.Effects" || !typeof(Effect).IsAssignableFrom(t) || t.IsAbstract)
                continue;
            var ctor = t.GetConstructor(instance, null, new[] { typeof(GraphicsDevice), typeof(EffectPool) }, null);
            if (ctor == null) continue;
            using (Effect fx = NewEffect(t, device, pool))
            using (Effect baseline = NewEffect(t, device, reference))
            {
                Check(Provider(fx) == expected && fx.EffectPool == pool && fx.Techniques.Count > 0,
                    "Wrong provider or pool for " + t.Name);
                Check(Provider(baseline) == "d3dx9_31.dll" &&
                    fx.Parameters.Count == baseline.Parameters.Count &&
                    fx.Techniques.Count == baseline.Techniques.Count, "Changed layout for " + t.Name);
                foreach (EffectTechnique technique in baseline.Techniques)
                    Check(fx.Techniques[technique.Name] != null, "Missing technique in " + t.Name);
                foreach (EffectParameter parameter in baseline.Parameters)
                    Check(fx.Parameters[parameter.Name] != null, "Missing parameter in " + t.Name);
                foreach (string name in new[] { "View", "Projection", "ViewProjection", "InverseViewProjection" })
                {
                    if (baseline.Parameters[name] == null) continue;
                    Matrix value = Matrix.CreateTranslation(2, checkedTypes + 1, 7);
                    camera.Parameters[name].SetValue(value);
                    original.Parameters[name].SetValue(value);
                    Check(fx.Parameters[name].GetValueMatrix() == baseline.Parameters[name].GetValueMatrix(),
                        "Changed shared " + name + " on " + t.Name);
                }
                checkedTypes++;
            }
        }
        Check(checkedTypes == 23, "Unexpected renderer constructor count " + checkedTypes);

        var water = assembly.GetType("PolygonHead.Effects.RenderDeferredLiquidEffect", true);
        var lava = assembly.GetType("PolygonHead.Effects.LavaEffect", true);
        var code = (byte[])assembly.GetType(water.FullName + "Code", true).GetField("CODE").GetValue(null);
        var source = Runtime.GetTemplate(device, code, CompilerOptions.NotCloneable, pool);
        using (var a = NewEffect(water, device, pool))
        using (var b = NewEffect(lava, device, pool))
        using (var local = NewEffect(water, device, null))
        using (var second = NewEffect(water, device, null))
        using (var skin = NewEffect(Type.GetType("XNAnimation.Effects.SkinnedModelBasicEffect, XNAnimation", true),
                                     device, pool))
        {
            Check(local.EffectPool == null && Provider(local) == expected &&
                skin.EffectPool == pool && Provider(skin) == expected, "Wrong water or character pool");
            var saved = Matrix.CreateTranslation(10, 8, 9);
            local.Parameters["World"].SetValue(saved);
            second.Parameters["World"].SetValue(Matrix.Identity);
            local.Parameters["View"].SetValue(saved);
            Camera(camera, a, b, 4);
            Check(local.Parameters["World"].GetValueMatrix() == saved &&
                local.Parameters["View"].GetValueMatrix() == saved, "Shared local water parameters");
            device.Reset();
            var replacement = (Effect)field.GetValue(manager);
            Check(replacement != camera && replacement.EffectPool == pool &&
                Provider(replacement) == expected, "Global camera reset failed");
            Camera(replacement, a, b, 5);
        }

        // A partial catalog must never split a renderer across providers.
        var group = typeof(Runtime).Assembly.GetType("MagickaFix.RendererEffects");
        var names = (string[])group.GetField("Names", Hidden).GetValue(null);
        var last = names[names.Length - 1];
        using (var incomplete = new EffectPool())
        {
            try
            {
                names[names.Length - 1] = "Unavailable";
                Runtime.PrepareRenderer(device, incomplete);
            }
            finally { names[names.Length - 1] = last; }
            using (var fallback = NewEffect(water, device, incomplete))
                Check(Provider(fallback) == "d3dx9_31.dll" && fallback.EffectPool == incomplete,
                    "Incomplete global pool published");
        }
        Effect other;
        using (var another = new EffectPool())
        {
            Runtime.PrepareRenderer(device, another);
            other = Runtime.GetTemplate(device, code, CompilerOptions.NotCloneable, another);
            Check(other != source && Provider(other) == expected, "Reused the wrong template");
        }
        Check(other.IsDisposed && !source.IsDisposed, "Global pool disposal affected another group");
        Console.WriteLine("Renderer constructors, global camera reset, independent water, fallback and disposal OK");
        return source;
    }

    static void CheckFallback(GraphicsDevice device, string root)
    {
        // Force an incomplete catalog on a fresh device. A failed preflight
        // must leave the requested asset and later calls on the original pool.
        string folder = Path.GetFullPath("Incomplete");
        Directory.CreateDirectory(Path.Combine(folder, "Shaders"));
        File.Copy(Path.Combine(root, @"Content\Shaders\DummyEffect.xnb"),
                  Path.Combine(folder, @"Shaders\DummyEffect.xnb"), true);
        var services = ShaderServices(device);
        using (var partial = new ContentManager(services, folder))
        using (var content = new ContentManager(services, Path.Combine(root, "Content")))
        {
            var dummy = Runtime.LoadShader(partial, "Shaders/DummyEffect");
            var later = Runtime.LoadShader(content, "Shaders/InvisibilityEffect");
            Check(Provider(dummy) == "d3dx9_31.dll" && Provider(later) == "d3dx9_31.dll" &&
                  dummy.EffectPool == later.EffectPool && Runtime.LocalDummy(device, dummy.EffectPool) == null,
                  "Failed preflight split the camera pool");
        }
        Console.WriteLine("All-or-nothing fallback OK");
    }

    static Effect Test(GraphicsDevice device, string game, out Effect renderer)
    {
        const string source = @"
float4 Tint;
float4 VS(float4 p : POSITION) : POSITION { return p; }
float4 PS() : COLOR0 { return Tint; }
technique Main { pass P { VertexShader = compile vs_2_0 VS(); PixelShader = compile ps_2_0 PS(); } }";
        var compiled = Effect.CompileEffectFromSource(source, null, null, CompilerOptions.None, TargetPlatform.Windows);
        Check(compiled.Success, "Test shader compilation failed");
        byte[] code = compiled.GetEffectCode();
        string expected = "d3dx9_31.dll";
        foreach (string name in new[] { "d3dx9_42.dll", "d3dx9_43.dll" })
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, name))) continue;
            expected = name;
        }
        Equipment(device, game, expected);
        var template = Runtime.GetTemplate(device, code, CompilerOptions.None, null);
        Verify(device, template, expected);
        using (var pool = new EffectPool())
        {
            var pooled = Runtime.GetTemplate(device, code, CompilerOptions.None, pool);
            Check(pooled.EffectPool == pool && Provider(pooled) == "d3dx9_31.dll", "Mixed native pools");
        }
        var create = Factory.GetMethod("CreateWith", Hidden);
        foreach (string name in new[] { "d3dx9_31.dll", "d3dx9_42.dll" })
        {
            object native = null;
            if (name == "d3dx9_42.dll")
            {
                if (!File.Exists(Path.Combine(Environment.SystemDirectory, name))) continue;
                native = Factory.GetMethod("Bind", Hidden).Invoke(null, new object[] { false });
            }
            using (var fx = (Effect)create.Invoke(null, new object[] { device, code, CompilerOptions.None, null, native }))
                Verify(device, fx, name);
        }
        renderer = Renderer(device, expected);
        return ShaderCopies(device, game, expected);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            using (Form window = new Form())
            {
                var pp = new PresentationParameters();
                pp.DeviceWindowHandle = window.Handle;
                pp.BackBufferWidth = pp.BackBufferHeight = 64;
                pp.BackBufferFormat = SurfaceFormat.Color;
                pp.IsFullScreen = false;
                Effect camera, renderer;
                using (var device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, DeviceType.Hardware, window.Handle, pp))
                    camera = Test(device, args[0], out renderer);
                Check(renderer.IsDisposed, "Renderer retained after device disposal");
                Check(camera.IsDisposed, "Camera retained after device disposal");
                using (var device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, DeviceType.Hardware, window.Handle, pp))
                    CheckFallback(device, args[0]);
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
