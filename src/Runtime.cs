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

        public static bool Preload(bool offline, string name)
        {
            // Multiplayer keeps eager loading for joins, revives and lookups by ID.
            return !offline || String.Equals(name, "wizard", StringComparison.OrdinalIgnoreCase);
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
