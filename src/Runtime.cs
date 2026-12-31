using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace MagickaFix
{
    public static class Runtime
    {
        // The supported game constructors use static shader byte arrays.
        // The template is never rendered or assigned game parameters.
        private sealed class Template
        {
            internal GraphicsDevice Device;
            internal byte[] Code;
            internal CompilerOptions Options;
            internal EffectPool Pool;
            internal Effect Source;

            internal void Release(object sender, EventArgs args)
            {
                lock (templates)
                {
                    if (!templates.Remove(this)) return;
                    Device.Disposing -= Release;
                    if (Pool != null) Pool.Disposing -= Release;
                    Source.Dispose();
                }
            }
        }

        private static readonly List<Template> templates = new List<Template>();

        public static Effect LoadShader(ContentManager content, string name)
        {
            return ContentEffects.Load(content, name);
        }

        public static Effect LocalDummy(GraphicsDevice device, EffectPool pool)
        {
            return ContentEffects.Find(device, pool, null);
        }

        public static void PrepareRenderer(GraphicsDevice device, EffectPool pool)
        {
            RendererEffects.Register(device, pool);
        }

        public static Effect GetTemplate(GraphicsDevice device, byte[] code,
                                         CompilerOptions options, EffectPool pool)
        {
            Effect shared = RendererEffects.Find(device, pool, code) ?? ContentEffects.Find(device, pool, code);
            if (shared != null) return shared;
            lock (templates)
            {
                foreach (Template entry in templates)
                {
                    if (ReferenceEquals(entry.Device, device) && ReferenceEquals(entry.Code, code) &&
                        entry.Options == options && ReferenceEquals(entry.Pool, pool))
                        return entry.Source;
                }

                Template item = new Template();
                item.Device = device;
                item.Code = code;
                item.Options = options;
                item.Pool = pool;
                item.Source = EffectFactory.Create(device, code, options & ~CompilerOptions.NotCloneable, pool);
                device.Disposing += item.Release;
                if (pool != null) pool.Disposing += item.Release;
                templates.Add(item);
                return item.Source;
            }
        }

        // DisposeCache owns only idle instances. These buffers are allocated by
        // each RadialBlur constructor and are not owned by the XNA base effect.
        public static void DisposeRadialBlur(Effect effect, VertexBuffer vertices,
                                             IndexBuffer indices, VertexDeclaration declaration)
        {
            effect.Dispose();
            if (vertices != null && !vertices.IsDisposed) vertices.Dispose();
            if (indices != null && !indices.IsDisposed) indices.Dispose();
            if (declaration != null && !declaration.IsDisposed) declaration.Dispose();
        }

        // XNA's default ReadAsset callback appends to one list for the entire
        // content manager. Keep that behavior, including for failed loads.
        // Each nested external asset gets its own callback and reference count.
        private sealed class AssetRead
        {
            internal List<IDisposable> Tracked;
            internal List<IDisposable> Mesh;

            internal void Record(IDisposable item)
            {
                Tracked.Add(item);
                if (item is Effect || item is VertexBuffer || item is IndexBuffer ||
                    item is VertexDeclaration)
                {
                    if (Mesh == null) Mesh = new List<IDisposable>();
                    Mesh.Add(item);
                }
            }
        }

        private static List<IDisposable> TrackingList(ContentManager owner)
        {
            try
            {
                var field = typeof(ContentManager).GetField("disposableAssets",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                return field == null ? null : field.GetValue(owner) as List<IDisposable>;
            }
            catch (MemberAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }

        public static Action<IDisposable> RecordAsset(ContentManager owner, out object record)
        {
            record = null;
            var tracked = TrackingList(owner);
            if (tracked == null) return null;
            var read = new AssetRead();
            read.Tracked = tracked;
            record = read;
            return read.Record;
        }

        // Some XNA wrappers compare native handles, which may already be released.
        private sealed class Identity : IEqualityComparer<IDisposable>
        {
            public bool Equals(IDisposable a, IDisposable b) { return ReferenceEquals(a, b); }
            public int GetHashCode(IDisposable item)
            {
                return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(item);
            }
        }

        private static HashSet<IDisposable> Pending(ref object pending)
        {
            if (pending == null) pending = new HashSet<IDisposable>(new Identity());
            return (HashSet<IDisposable>)pending;
        }

        public static void ForgetReleasedLevel(ref object pending, IDisposable level, IDisposable model)
        {
            // The game has just disposed both. Their finalizers repeat Dispose.
            GC.SuppressFinalize(level);
            Pending(ref pending).Add(level);
            if (model == null) return;
            GC.SuppressFinalize(model);
            Pending(ref pending).Add(model);
        }

        public static void ReleaseAsset(object asset, object record, ref object pending)
        {
            var read = record as AssetRead;
            if (read == null || asset == null) return;
            string type = asset.GetType().FullName;
            if (type == "XNAnimation.SkinnedModel")
            {
                // Dec has already called Dispose. This finalizer also repeats it.
                GC.SuppressFinalize(asset);
                Pending(ref pending).Add((IDisposable)asset);
            }
            else if (!(asset is Model) && type != "Magicka.Levels.LevelModel") return;

            // Only untrack the original inline mesh data after the last owner.
            // Leave external textures and later replacements alone. In particular,
            // do not dispose a live resource still referenced by a renderer.
            if (read.Mesh != null) Pending(ref pending).UnionWith(read.Mesh);
        }

        public static void FinishUnload(ContentManager owner, ref object pending)
        {
            var released = pending as HashSet<IDisposable>;
            pending = null;
            var tracked = TrackingList(owner);
            if (tracked == null) return;
            tracked.RemoveAll(delegate(IDisposable item)
            {
                if (released != null && released.Contains(item)) return true;
                GraphicsResource resource = item as GraphicsResource;
                if (resource != null) return resource.IsDisposed;
                Effect effect = item as Effect;
                if (effect != null) return effect.IsDisposed;
                VertexDeclaration declaration = item as VertexDeclaration;
                return declaration != null && declaration.IsDisposed;
            });
        }

        // Use the profile's own IDs for network spawns, restores and revives.
        // Never construct an asset path from a number supplied by a peer.
        private static readonly Dictionary<int, string> deferred = new Dictionary<int, string>();

        public static void ResetAvatarIds()
        {
            lock (deferred) deferred.Clear();
        }

        public static bool Preload(string name, int id)
        {
            if (String.Equals(name, "wizard", StringComparison.OrdinalIgnoreCase)) return true;
            lock (deferred) deferred[id] = name;
            return false;
        }

        public static string DeferredAvatar(int id)
        {
            lock (deferred)
            {
                string name;
                return deferred.TryGetValue(id, out name) ? name : null;
            }
        }

        public static T Resolve<T>(Dictionary<string, T> avatars, string name, ContentManager content)
            where T : class
        {
            lock (avatars)
            {
                // The original profile enumeration determines the complete set of allowed keys.
                T result = avatars[name];
                if (result == null)
                {
                    result = content.Load<T>("Data/Characters/" + name);
                    if (result == null) throw new ContentLoadException("Missing avatar " + name);
                    avatars[name] = result;
                }
                return result;
            }
        }
    }
}
