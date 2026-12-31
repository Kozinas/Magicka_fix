using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

// Real level readers and XNA resources, without a game loop, Steam or a player profile.
class Scenes : IServiceProvider
{
    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    GraphicsDeviceManager manager;

    public object GetService(Type type)
    {
        return type.IsInstanceOfType(manager) ? manager : null;
    }

    static object Blank(Type type)
    {
        object value = FormatterServices.GetUninitializedObject(type);
        GC.SuppressFinalize(value);
        return value;
    }

    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }

    static object Member(object instance, string name)
    {
        return instance.GetType().GetField(name, All).GetValue(instance);
    }

    static VertexBuffer CheckGeometry(object level)
    {
        var model = level.GetType().GetProperty("Model", All).GetValue(level, null);
        var roots = (Array)Member(model, "mBiTrees");
        var channels = (Array)Member(model, "mRenderData");
        Assert(channels.Length == 3, "Missing render channel");
        int copied = 0;
        VertexBuffer sample = null;
        for (int i = 0; i < roots.Length; i++)
        {
            object root = roots.GetValue(i);
            var fx = (Effect)Member(root, "mEffect");
            if (fx.GetType().FullName != "PolygonHead.Effects.RenderDeferredEffect") continue;
            Assert(fx.IsDisposed, "Still holding a temporary static geometry effect");
            var vertices = (VertexBuffer)Member(root, "mVertexBuffer");
            Assert(!vertices.IsDisposed && !((IndexBuffer)Member(root, "mIndexBuffer")).IsDisposed &&
                !((VertexDeclaration)Member(root, "mVertexDeclaration")).IsDisposed, "Disposed live geometry");
            object first = null;
            foreach (Array channel in channels)
            {
                Assert(channel.Length == roots.Length, "Incomplete channel");
                var data = channel.GetValue(i);
                Assert(ReferenceEquals(Member(data, "mTree"), root), "Wrong render tree");
                Assert((int)Member(data, "mEffect") == fx.GetType().GetHashCode(), "Wrong effect key");
                Assert((int)Member(data, "mVerticesHash") == vertices.GetHashCode(), "Wrong vertex key");
                var material = Member(data, "mRenderDeferredMaterial");
                foreach (var field in material.GetType().GetFields(All))
                {
                    if (field.IsStatic) continue;
                    var value = field.GetValue(material);
                    var texture = value as Texture;
                    Assert(texture == null || !texture.IsDisposed, "Disposed a material texture");
                    if (first != null)
                        Assert(Object.Equals(value, field.GetValue(first)), "Material mismatch " + field.Name);
                }
                if (first == null) first = material;
            }
            copied++;
            sample = vertices;
        }
        Assert(copied > 0, "No deferred geometry exercised");
        return sample;
    }

    static WeakReference Cycle(ContentManager first, ContentManager second,
                               List<IDisposable> tracked, string path)
    {
        var level = first.Load<object>(path);
        Assert(ReferenceEquals(level, second.Load<object>(path)), "Expected a shared level");
        var vertices = CheckGeometry(level);
        first.Unload();
        Assert(!vertices.IsDisposed && tracked.Contains(vertices), "Released a shared vertex buffer");
        Assert(ReferenceEquals(vertices, CheckGeometry(level)), "Geometry changed on first unload");
        second.Unload();
        Assert(vertices.IsDisposed && tracked.Count == 0, "Stale resources after the last owner unloaded");
        return new WeakReference(level);
    }

    // Keep a plain XNA model and a skinned model across a real level unload.
    // Effects on ordinary models can still be in use by the renderer.
    static WeakReference[] Highlands(ContentManager scene, ContentManager other,
                                      List<IDisposable> tracked, MethodInfo reset, string root)
    {
        string village = Path.Combine(root, @"Levels\Highlands\hl_s5BF");
        string plain = Path.Combine(root, @"Models\Characters\gib_generic01");
        string animated = Path.Combine(root, @"Models\Characters\Human\villager_male01_0");
        reset.Invoke(null, null);
        scene.Load<object>(Path.Combine(root, @"Levels\Highlands\hl_s4"));
        scene.Unload();
        Assert(tracked.Count == 0, "Ruins left stale resources");
        reset.Invoke(null, null);
        scene.Load<object>(village);
        var model = (Model)scene.Load<object>(plain);
        object character = scene.Load<object>(animated);
        Assert(ReferenceEquals(model, other.Load<object>(plain)), "Plain model cache miss");
        Assert(ReferenceEquals(character, other.Load<object>(animated)), "Character cache miss");
        var mesh = model.Meshes[0];
        var effect = mesh.MeshParts[0].Effect;
        Effect skinned = tracked.Find(delegate(IDisposable item)
        {
            return item.GetType().FullName == "XNAnimation.Effects.SkinnedModelBasicEffect";
        }) as Effect;
        Assert(skinned != null && tracked.Contains(effect), "Missing mesh effects");
        scene.Unload();
        Assert(tracked.Contains(effect) && tracked.Contains(skinned) && !effect.IsDisposed &&
               !skinned.IsDisposed && !mesh.VertexBuffer.IsDisposed && !mesh.IndexBuffer.IsDisposed,
               "First owner invalidated shared meshes");
        Assert(skinned.Techniques.Count > 0 && effect.Techniques.Count > 0, "Shared effects unavailable");
        other.Unload();
        Assert(skinned.IsDisposed && tracked.Count == 0, "Model tracking leak after last owner");
        Assert(!effect.IsDisposed && !mesh.VertexBuffer.IsDisposed, "Disposed a borrowed model");
        reset.Invoke(null, null);
        return new WeakReference[] { new WeakReference(model), new WeakReference(character),
            new WeakReference(effect), new WeakReference(mesh.VertexBuffer), new WeakReference(skinned) };
    }

    static void CheckFallback(GraphicsDevice device, ContentManager owner, List<IDisposable> tracked)
    {
        // Simulate a reader that failed after registering its first resource.
        object record, pending = null;
        var add = MagickaFix.Runtime.RecordAsset(owner, out record);
        using (var borrowed = new BasicEffect(device, null))
        {
            add(borrowed);
            MagickaFix.Runtime.ReleaseAsset(new object(), record, ref pending);
            MagickaFix.Runtime.FinishUnload(owner, ref pending);
            Assert(tracked.Contains(borrowed) && !borrowed.IsDisposed, "Removed an unfamiliar asset");
        }
        MagickaFix.Runtime.FinishUnload(owner, ref pending);
        Assert(tracked.Count == 0, "Disposed test resource retained");
    }

    static Color[] DrawWater(GraphicsDevice device, object data, Effect water, string technique)
    {
        using (var target = new RenderTarget2D(device, 64, 64, 1, SurfaceFormat.Color))
        {
            device.SetRenderTarget(0, target);
            device.Clear(Color.Magenta);
            device.RenderState.CullMode = CullMode.None;
            device.RenderState.DepthBufferEnable = false;
            device.VertexDeclaration = (VertexDeclaration)Member(data, "mVertexDeclaration");
            device.Vertices[0].SetSource((VertexBuffer)Member(data, "mVertices"), 0, (int)Member(data, "mVertexStride"));
            device.Indices = (IndexBuffer)Member(data, "mIndices");
            var eye = new Vector3(0, 200, 0);
            var view = Matrix.CreateLookAt(eye, Vector3.Zero, Vector3.Forward);
            var projection = Matrix.CreateOrthographic(300, 300, 1, 400);
            water.Parameters["World"].SetValue(Matrix.Identity);
            water.Parameters["View"].SetValue(view);
            water.Parameters["Projection"].SetValue(projection);
            water.Parameters["ViewProjection"].SetValue(view * projection);
            water.Parameters["CameraPosition"].SetValue(eye);
            water.CurrentTechnique = water.Techniques[technique];
            water.Begin();
            foreach (EffectPass pass in water.CurrentTechnique.Passes)
            {
                pass.Begin();
                data.GetType().GetMethod("Draw", All).Invoke(data, new object[] { water, null });
                pass.End();
            }
            water.End();
            device.SetRenderTarget(0, (RenderTarget2D)null);
            device.Vertices[0].SetSource(null, 0, 0);
            device.Indices = null;
            var pixels = new Color[64 * 64];
            target.GetTexture().GetData<Color>(pixels);
            return pixels;
        }
    }

    static void Swamp(GraphicsDevice device, ContentManager owner, MethodInfo reset, string root, EffectPool pool)
    {
        var type = Type.GetType("PolygonHead.Effects.RenderDeferredLiquidEffect, PolygonHead", true);
        int surfaces = 0, rendered = 0;
        using (var legacy = new EffectPool())
        using (var reference = (Effect)Activator.CreateInstance(type, new object[] { device, legacy }))
        using (var global = (Effect)Activator.CreateInstance(type, new object[] { device, pool }))
        using (var local = (Effect)Activator.CreateInstance(type, new object[] { device, null }))
        foreach (string name in new[] { "1", "2", "2S", "3", "4", "5", "6", "7BF" })
        {
            reset.Invoke(null, null);
            object level = owner.Load<object>(Path.Combine(root, @"Levels\Swamp\sw_s" + name));
            var liquids = (Array)Member(level, "mWaters");
            foreach (object liquid in liquids)
            {
                Assert(liquid.GetType().Name == "Water", "Unexpected Swamp liquid");
                surfaces++;
                if (name != "2") continue;
                rendered++;
                object data = ((Array)Member(liquid, "mRenderData")).GetValue(0);
                foreach (string technique in new[] { "Default", "Depth" })
                {
                    Color[] expected = DrawWater(device, data, reference, technique);
                    Color[] actual = DrawWater(device, data, global, technique);
                    Color[] independent = DrawWater(device, data, local, technique);
                    int drawn = 0;
                    for (int i = 0; i < actual.Length; i++)
                    {
                        if (expected[i] != Color.Magenta) drawn++;
                        Assert(expected[i] == actual[i] && actual[i] == independent[i],
                            "Water pixels changed in " + technique);
                    }
                    Console.WriteLine("Water {0} matched on {1} pixels", technique, drawn);
                    Assert(drawn != 0, "Empty water render");
                }
            }
            owner.Unload();
        }
        Assert(surfaces == 11 && rendered == 2, "Unexpected water surface count");
        Console.WriteLine("All eight Swamp models and eleven water surfaces loaded");
    }

    void Test(GraphicsDevice device, string gamePath)
    {
        manager = (GraphicsDeviceManager)Blank(typeof(GraphicsDeviceManager));
        typeof(GraphicsDeviceManager).GetField("device", All).SetValue(manager, device);
        Assembly game = Assembly.LoadFrom(Path.GetFullPath("Magicka.exe"));
        Type render = Assembly.LoadFrom(Path.GetFullPath("PolygonHead.dll")).GetType("PolygonHead.RenderManager", true);
        object singleton = render.GetProperty("Instance").GetValue(null, null);
        render.GetField("mDevice", All).SetValue(singleton, device);
        Type settings = game.GetType("Magicka.GlobalSettings", true);
        settings.GetField("mSingelton", All).SetValue(null, Blank(settings));
        Type shared = game.GetType("Magicka.SharedContentManager", true);
        MethodInfo reset = game.GetType("Magicka.Levels.AnimatedLevelPart", true).GetMethod("ClearHandles", All);
        string root = Path.Combine(gamePath, "content");
        using (EffectPool pool = new EffectPool())
        {
            MagickaFix.Runtime.PrepareRenderer(device, pool);
            FieldInfo dummy = render.GetField("mGlobalDummy", All);
            using (Effect global = (Effect)Activator.CreateInstance(dummy.FieldType, All,
                null, new object[] { device, pool }, null))
            using (ContentManager first = (ContentManager)Activator.CreateInstance(shared, All, null, new object[] { this }, null))
            using (ContentManager second = (ContentManager)Activator.CreateInstance(shared, All, null, new object[] { this }, null))
            {
                dummy.SetValue(singleton, global);
                var common = (ContentManager)shared.GetField("sCommon", All).GetValue(null);
                common.RootDirectory = root;
                var tracked = (List<IDisposable>)typeof(ContentManager).GetField("disposableAssets", All).GetValue(common);
                string[] scenes = { "6", "7BF", "2", "6", "7BF" };
                WeakReference old = null;
                for (int i = 0; i < scenes.Length; i++)
                {
                    // The game's loader clears these static handles before reading a new level.
                    reset.Invoke(null, null);
                    string path = Path.Combine(root, @"Levels\Havindr\havindr_s" + scenes[i]);
                    WeakReference current = Cycle(first, second, tracked, path);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    Assert(old == null || !old.IsAlive, "The previous level is still rooted");
                    old = current;
                }
                reset.Invoke(null, null);
                CheckFallback(device, common, tracked);
                var animation = Assembly.LoadFrom(Path.GetFullPath("XNAnimation.dll"))
                    .GetType("XNAnimation.Effects.SkinnedModelBasicEffect", true);
                animation.GetField("DefaultEffectPool", All).SetValue(null, pool);
                Swamp(device, first, reset, root, pool);
                for (int i = 0; i < 4; i++)
                {
                    var oldMeshes = Highlands(first, second, tracked, reset, root);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    foreach (var weak in oldMeshes) Assert(!weak.IsAlive, "A released model is still rooted");
                }
            }
        }
        Console.WriteLine("Scenes OK: geometry channels, Havindr and Highlands ownership, mesh release, fallback and collection");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            using (Form form = new Form())
            {
                var pp = new PresentationParameters();
                pp.IsFullScreen = false;
                pp.DeviceWindowHandle = form.Handle;
                pp.BackBufferWidth = pp.BackBufferHeight = 64;
                pp.BackBufferFormat = SurfaceFormat.Color;
                using (var device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, DeviceType.Hardware, form.Handle, pp))
                    new Scenes().Test(device, args[0]);
            }
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
