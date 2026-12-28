using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace MagickaFix
{
    public static class Runtime
    {
        // Called only for static byte arrays in four game effect constructors.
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

        public static Effect GetTemplate(GraphicsDevice device, byte[] code,
                                         CompilerOptions options, EffectPool pool)
        {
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
                item.Source = new Effect(device, code, options & ~CompilerOptions.NotCloneable, pool);
                device.Disposing += item.Release;
                if (pool != null) pool.Disposing += item.Release;
                templates.Add(item);
                return item.Source;
            }
        }

        // XNA 3.1 retains every IDisposable read with a null tracking callback until
        // the shared manager shuts down, including levels the game has released.
        // Keep the framework's ownership of anything still live or unfamiliar.
        private static bool DisposedGraphicsObject(IDisposable item)
        {
            GraphicsResource resource = item as GraphicsResource;
            if (resource != null) return resource.IsDisposed;
            Effect effect = item as Effect;
            if (effect != null) return effect.IsDisposed;
            VertexDeclaration declaration = item as VertexDeclaration;
            return declaration != null && declaration.IsDisposed;
        }

        public static void ForgetReleasedLevel(ContentManager owner, IDisposable level, IDisposable model)
        {
            // Called only after the last reference and a successful LevelModel.Dispose.
            // Both model finalizers just repeat Dispose on the same resources.
            List<IDisposable> tracked;
            try
            {
                var field = typeof(ContentManager).GetField("disposableAssets",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (field == null) return;
                tracked = field.GetValue(owner) as List<IDisposable>;
            }
            catch (MemberAccessException) { return; }
            catch (System.Security.SecurityException) { return; }
            if (tracked == null) return;
            GC.SuppressFinalize(level);
            if (model != null) GC.SuppressFinalize(model);
            tracked.RemoveAll(delegate(IDisposable item)
            {
                return ReferenceEquals(item, level) || (model != null && ReferenceEquals(item, model)) ||
                    DisposedGraphicsObject(item);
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
