using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace MagickaFix.Build
{
    // Only writes to newly created staging directories. Never edits loaded files in place.
    internal static class Rewrite
    {
        internal const string Exe = "Magicka.exe";
        internal const string Render = "PolygonHead.dll";
        internal const string Animation = "XNAnimation.dll";
        internal const string Runtime = "MagickaFix.dll";
        internal static readonly string[] Originals = { Exe, Render, Animation };
        internal const string Stock = "A896E05A3CFF65CF9BAB4E67E13AE72CB428D99AA93098CF6A8DD8CBC3112EE7";
        internal const string WithLaa = "38C9DCF39C4BE76066DEA05941C40DB3C612E7CDF5A44FA795BB64B8FEB71BED";

        internal static string Hash(string file)
        {
            using (var input = File.OpenRead(file))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        internal static void CheckSource(string name, string hash)
        {
            if (name == Exe && (hash == Stock || hash == WithLaa)) return;
            if (name == Render && hash == "B43450B31BA5865DB85B9589D7D9AC679D9C1D365B54C6521198B431603CC514") return;
            if (name == Animation && hash == "ADC8233225604AB0C4FCBAA50BB9FD53D558183D94C4518A2A1261D6F5371C62") return;
            throw new InvalidDataException("Unsupported file " + name + " (SHA256 " + hash + ").");
        }

        private static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException(reason);
        }

        internal static bool CheckLaa(string path, bool enable)
        {
            using (var stream = File.Open(path, FileMode.Open, enable ? FileAccess.ReadWrite : FileAccess.Read))
            using (var input = new BinaryReader(stream))
            {
                Require(input.ReadUInt16() == 0x5A4D, "Invalid MZ header.");
                stream.Position = 0x3c;
                int pe = input.ReadInt32();
                stream.Position = pe;
                Require(input.ReadUInt32() == 0x4550 && input.ReadUInt16() == 0x14c, "Expected PE x86.");
                stream.Position = pe + 22;
                ushort flags = input.ReadUInt16();
                Require(input.ReadUInt16() == 0x10b && (flags & 0x2002) == 2, "Expected a PE32 executable.");
                if (enable && (flags & 0x20) == 0)
                {
                    stream.Position = pe + 22;
                    stream.WriteByte((byte)(flags | 0x20));
                }
                return (flags & 0x20) != 0;
            }
        }

        private static MethodDefinition Method(TypeDefinition type, string name)
        {
            return type.Methods.Single(m => m.Name == name);
        }

        private static void CacheEffect(TypeDefinition type, MethodReference factory)
        {
            const string xna = "Microsoft.Xna.Framework.Graphics.";
            var ctor = type.Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 2 &&
                m.Parameters[1].ParameterType.FullName == xna + "EffectPool");
            var body = ctor.Body;
            var code = body.Instructions;
            var call = code.Single(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference &&
                ((MethodReference)i.Operand).Name == ".ctor" &&
                ((MethodReference)i.Operand).DeclaringType.FullName == xna + "Effect");
            var original = (MethodReference)call.Operand;
            Require(code[0].OpCode == OpCodes.Ldarg_0 && code[1].OpCode == OpCodes.Ldarg_1 &&
                original.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(
                    factory.Parameters.Select(p => p.ParameterType.FullName)), "Unexpected effect constructor.");

            // Keep the original base class. Preserve the device on the stack, let the
            // game select its shader variant, then call XNA's protected copy constructor.
            var copy = new MethodReference(".ctor", original.ReturnType, original.DeclaringType);
            copy.HasThis = true;
            copy.Parameters.Add(new ParameterDefinition(original.Parameters[0].ParameterType));
            copy.Parameters.Add(new ParameterDefinition(original.DeclaringType));
            var il = body.GetILProcessor();
            il.InsertAfter(code[1], il.Create(OpCodes.Dup));
            call.Operand = factory;
            il.InsertAfter(call, il.Create(OpCodes.Call, copy));
        }

        private static void DeferAvatars(ModuleDefinition mod, TypeDefinition runtime)
        {
            var avatars = mod.GetType("Magicka.GameLogic.Entities.CharacterTemplate");
            var play = mod.GetType("Magicka.GameLogic.GameStates.PlayState");
            var net = mod.GetType("Magicka.Network.NetworkManager");
            var init = Method(avatars, "InitialisePlayerAvatarCache");
            var get = Method(avatars, "GetCharacterTemplate");
            var il = init.Body.GetILProcessor();
            var code = init.Body.Instructions;
            var path = code.Single(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "Data/Characters/");
            var add = code.Single(i => i.OpCode == OpCodes.Callvirt && ((MethodReference)i.Operand).Name == "Add");
            var entry = add.Previous.Previous.Previous.Previous;
            Require(path.Next.OpCode == OpCodes.Ldloca_S && path.Next.Next.OpCode == OpCodes.Ldfld &&
                entry.OpCode == OpCodes.Ldsfld && ((FieldReference)entry.Operand).Name == "sCachedAvatarTemplates" &&
                add.Previous.OpCode == OpCodes.Ldloc_2, "Unexpected avatar cache initialization.");

            // Retain the game's enumeration, validation, full key set and reset.
            // Each deferred slot is populated on the first request for that avatar.
            il.InsertBefore(path, il.Create(OpCodes.Call, Method(net, "get_IsOffline")));
            il.InsertBefore(path, il.Create(OpCodes.Ldloca_S, (VariableDefinition)path.Next.Operand));
            il.InsertBefore(path, il.Create(OpCodes.Ldfld, (FieldReference)path.Next.Next.Operand));
            il.InsertBefore(path, il.Create(OpCodes.Call, mod.ImportReference(Method(runtime, "Preload"))));
            il.InsertBefore(path, il.Create(OpCodes.Brtrue, path));
            il.InsertBefore(path, il.Create(OpCodes.Ldnull));
            il.InsertBefore(path, il.Create(OpCodes.Stloc_2));
            il.InsertBefore(path, il.Create(OpCodes.Br, entry));
            foreach (var i in code)
            {
                if (i.OpCode == OpCodes.Br_S) i.OpCode = OpCodes.Br;
                if (i.OpCode == OpCodes.Brtrue_S) i.OpCode = OpCodes.Brtrue;
            }

            // Use the active level's ContentManager without retaining a disposed level.
            var lookup = get.Body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt);
            Require(((MethodReference)lookup.Operand).Name == "get_Item", "Unexpected avatar lookup.");
            var resolve = new GenericInstanceMethod(mod.ImportReference(Method(runtime, "Resolve")));
            resolve.GenericArguments.Add(avatars);
            il = get.Body.GetILProcessor();
            var ret = get.Body.Instructions.Last();
            Require(ret.OpCode == OpCodes.Ret, "Expected a return.");
            // On a hit (including normal multiplayer) use the original lookup alone.
            il.InsertBefore(ret, il.Create(OpCodes.Dup));
            il.InsertBefore(ret, il.Create(OpCodes.Brtrue, ret));
            il.InsertBefore(ret, il.Create(OpCodes.Pop));
            il.InsertBefore(ret, il.Create(OpCodes.Ldsfld, (FieldReference)entry.Operand));
            il.InsertBefore(ret, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(ret, il.Create(OpCodes.Call, Method(play, "get_RecentPlayState")));
            il.InsertBefore(ret, il.Create(OpCodes.Callvirt, Method(play, "get_Content")));
            il.InsertBefore(ret, il.Create(OpCodes.Call, resolve));
        }

        internal static void Stage(string source, string dest)
        {
            var helper = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Runtime);
            foreach (string file in Originals) CheckSource(file, Hash(Path.Combine(source, file)));
            File.Copy(helper, Path.Combine(dest, Runtime));
            using (var library = AssemblyDefinition.ReadAssembly(helper))
            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(source);
                resolver.AddSearchDirectory(dest);
                var runtime = library.MainModule.GetType("MagickaFix.Runtime");
                foreach (string name in Originals)
                {
                    var path = Path.Combine(dest, name);
                    using (var asm = AssemblyDefinition.ReadAssembly(Path.Combine(source, name),
                        new ReaderParameters { AssemblyResolver = resolver }))
                    {
                        var mod = asm.MainModule;
                        Require(!asm.Name.HasPublicKey && mod.Runtime == TargetRuntime.Net_2_0 &&
                            mod.Architecture == TargetArchitecture.I386, "Expected unsigned .NET 2.0 x86 assembly.");
                        if (name == Exe)
                            DeferAvatars(mod, runtime);
                        else
                        {
                            var factory = mod.ImportReference(Method(runtime, "GetTemplate"));
                            if (name == Animation)
                                CacheEffect(mod.GetType("XNAnimation.Effects.SkinnedModelBasicEffect"), factory);
                            else
                                foreach (string effect in new[] { "RenderDeferredEffect",
                                    "SkinnedModelDeferredEffect", "SkinnedModelDeferredNormalMappedEffect" })
                                    CacheEffect(mod.GetType("PolygonHead.Effects." + effect), factory);
                        }
                        asm.Write(path);
                    }
                    if (name == Exe)
                    {
                        CheckLaa(path, true);
                        Require(CheckLaa(path, false), "LAA verification failed.");
                    }
                    using (var check = AssemblyDefinition.ReadAssembly(path))
                    {
                        var mod = check.MainModule;
                        Require(mod.Runtime == TargetRuntime.Net_2_0 &&
                            mod.AssemblyReferences.Any(a => a.Name == "MagickaFix") &&
                            mod.AssemblyReferences.All(a => a.Name != "mscorlib" || a.Version.Major <= 2) &&
                            (mod.Attributes & ModuleAttributes.Required32Bit) != 0, "Unexpected CLR dependencies.");
                    }
                }
            }
        }
    }
}
