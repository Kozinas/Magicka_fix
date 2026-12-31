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
        internal const string Api = "GameSparks.Api.dll";
        internal const string Transport = "GameSparks.dll";
        internal const string Runtime = "MagickaFix.dll";
        internal static readonly string[] Originals = { Exe, Render, Animation, Api, Transport };
        internal const string Stock = "A896E05A3CFF65CF9BAB4E67E13AE72CB428D99AA93098CF6A8DD8CBC3112EE7";
        internal const string WithLaa = "38C9DCF39C4BE76066DEA05941C40DB3C612E7CDF5A44FA795BB64B8FEB71BED";

        internal static string Hash(string file)
        {
            using (var input = File.OpenRead(file))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        internal static bool SupportedOriginalExe(string hash)
        {
            return hash == Stock || hash == WithLaa;
        }

        internal static void CheckSource(string name, string hash)
        {
            if (name == Exe && SupportedOriginalExe(hash)) return;
            if (name == Render && hash == "B43450B31BA5865DB85B9589D7D9AC679D9C1D365B54C6521198B431603CC514") return;
            if (name == Animation && hash == "ADC8233225604AB0C4FCBAA50BB9FD53D558183D94C4518A2A1261D6F5371C62") return;
            if (name == Api && hash == "B59F48E2FA4476574CF620B00F6E15A344B1793980646E5A2B85E3C9D27746FF") return;
            if (name == Transport && hash == "E552EB1340928321414F3EA8280EAA5824E132AEB903AEFAA423097E0D7DE09E") return;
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

        // All direct XNA bytecode constructors in the supported renderer. The
        // post-processing base also serves the two screen transitions.
        static readonly string[] RendererConstructors = {
            "RenderDeferredEffect", "SkinnedModelDeferredEffect", "SkinnedModelDeferredNormalMappedEffect",
            "RenderDeferredLiquidEffect", "LavaEffect", "AdditiveEffect", "GUIBasicEffect",
            "PostProcessingEffect", "SpotLightEffect", "PointLightEffect", "BatchedPointLightEffect",
            "HardwareInstancedProjectionEffect", "ProjectionEffect", "ParticleEffect", "DummyEffect"
        };

        private static void CacheEffect(TypeDefinition type, MethodReference factory)
        {
            const string xna = "Microsoft.Xna.Framework.Graphics.";
            int args = type.Name == "PostProcessingEffect" ? 3 : 2;
            var ctor = type.Methods.Single(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == args &&
                m.Parameters[args - 1].ParameterType.FullName == xna + "EffectPool");
            var body = ctor.Body;
            var code = body.Instructions;
            var call = code.Single(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference &&
                ((MethodReference)i.Operand).Name == ".ctor" &&
                ((MethodReference)i.Operand).DeclaringType.FullName == xna + "Effect");
            var original = (MethodReference)call.Operand;
            // GUIBasicEffect initializes its transform before the base call.
            var device = code.Single(i => i.OpCode == OpCodes.Ldarg_1 && i.Previous != null &&
                i.Previous.OpCode == OpCodes.Ldarg_0 && i.Offset < call.Offset);
            Require(ctor.Parameters[0].ParameterType.FullName == xna + "GraphicsDevice" &&
                original.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(
                    factory.Parameters.Select(p => p.ParameterType.FullName)), "Unexpected effect constructor.");

            // Keep the original base class. Preserve the device on the stack, let the
            // game select its shader variant, then call XNA's protected copy constructor.
            var copy = new MethodReference(".ctor", original.ReturnType, original.DeclaringType);
            copy.HasThis = true;
            copy.Parameters.Add(new ParameterDefinition(original.Parameters[0].ParameterType));
            copy.Parameters.Add(new ParameterDefinition(original.DeclaringType));
            var il = body.GetILProcessor();
            il.InsertAfter(device, il.Create(OpCodes.Dup));
            call.Operand = factory;
            il.InsertAfter(call, il.Create(OpCodes.Call, copy));
        }

        static void PrepareRenderer(ModuleDefinition mod, TypeDefinition runtime)
        {
            var init = Method(mod.GetType("PolygonHead.RenderManager"), "Initialize");
            var il = init.Body.GetILProcessor();
            var pool = init.Body.Instructions.Single(i => i.OpCode == OpCodes.Newobj &&
                ((MethodReference)i.Operand).DeclaringType.FullName == "Microsoft.Xna.Framework.Graphics.EffectPool");
            Require(pool.Next.OpCode == OpCodes.Stloc_1 && init.Parameters.Count == 1 &&
                init.Parameters[0].ParameterType.FullName == "Microsoft.Xna.Framework.Graphics.GraphicsDevice",
                "Unexpected global renderer pool.");
            var start = pool.Next.Next;
            il.InsertBefore(start, il.Create(OpCodes.Ldarg_1));
            il.InsertBefore(start, il.Create(OpCodes.Ldloc_1));
            il.InsertBefore(start, il.Create(OpCodes.Call, mod.ImportReference(Method(runtime, "PrepareRenderer"))));
        }

        internal static bool HasRendererEffects(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
            {
                var init = Method(mod.GetType("PolygonHead.RenderManager"), "Initialize");
                if (init.Body.Instructions.Count(i => Calls(i, "MagickaFix.Runtime", "PrepareRenderer")) != 1)
                    return false;
                foreach (string name in RendererConstructors)
                {
                    var type = mod.GetType("PolygonHead.Effects." + name);
                    if (type == null || type.Methods.Where(m => m.IsConstructor && m.HasBody)
                        .SelectMany(m => m.Body.Instructions).Count(i => Calls(i, "MagickaFix.Runtime", "GetTemplate") &&
                            i.Next != null && Calls(i.Next, "Microsoft.Xna.Framework.Graphics.Effect", ".ctor") &&
                            ((MethodReference)i.Next.Operand).Parameters.Count == 2) != 1) return false;
                }
                return true;
            }
        }

        private static void DeferAvatars(ModuleDefinition mod, TypeDefinition runtime)
        {
            var avatars = mod.GetType("Magicka.GameLogic.Entities.CharacterTemplate");
            var play = mod.GetType("Magicka.GameLogic.GameStates.PlayState");
            var slot = mod.GetType("Magicka.GameLogic.Profile").NestedTypes.Single(t => t.Name == "PlayableAvatar");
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
            var reset = mod.ImportReference(Method(runtime, "ResetAvatarIds"));
            il.InsertBefore(code.First(), il.Create(OpCodes.Call, reset));
            var clear = Method(avatars, "ClearCache").Body;
            clear.GetILProcessor().InsertBefore(clear.Instructions.First(), Instruction.Create(OpCodes.Call, reset));
            il.InsertBefore(path, il.Create(OpCodes.Ldloca_S, (VariableDefinition)path.Next.Operand));
            il.InsertBefore(path, il.Create(OpCodes.Ldfld, (FieldReference)path.Next.Next.Operand));
            il.InsertBefore(path, il.Create(OpCodes.Ldloca_S, (VariableDefinition)path.Next.Operand));
            il.InsertBefore(path, il.Create(OpCodes.Ldfld, slot.Fields.Single(f => f.Name == "Type")));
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
            // On a hit use the original lookup alone.
            il.InsertBefore(ret, il.Create(OpCodes.Dup));
            il.InsertBefore(ret, il.Create(OpCodes.Brtrue, ret));
            il.InsertBefore(ret, il.Create(OpCodes.Pop));
            il.InsertBefore(ret, il.Create(OpCodes.Ldsfld, (FieldReference)entry.Operand));
            il.InsertBefore(ret, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(ret, il.Create(OpCodes.Call, Method(play, "get_RecentPlayState")));
            il.InsertBefore(ret, il.Create(OpCodes.Callvirt, Method(play, "get_Content")));
            il.InsertBefore(ret, il.Create(OpCodes.Call, resolve));

            // The original numeric lookup returns null on a miss. Preserve that result
            // for NPCs and unknown IDs. Resolve profile-backed misses outside its catch.
            var byId = Method(avatars, "GetCachedTemplate");
            il = byId.Body.GetILProcessor();
            ret = byId.Body.Instructions.Last();
            Require(ret.OpCode == OpCodes.Ret && ret.Previous.OpCode == OpCodes.Ldloc_0 &&
                byId.Parameters.Single().ParameterType.MetadataType == MetadataType.Int32,
                "Unexpected numeric template lookup.");
            var missing = il.Create(OpCodes.Pop);
            il.InsertBefore(ret, il.Create(OpCodes.Dup));
            il.InsertBefore(ret, il.Create(OpCodes.Brtrue, ret));
            il.InsertBefore(ret, il.Create(OpCodes.Pop));
            il.InsertBefore(ret, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(ret, il.Create(OpCodes.Call, mod.ImportReference(Method(runtime, "DeferredAvatar"))));
            il.InsertBefore(ret, il.Create(OpCodes.Dup));
            il.InsertBefore(ret, il.Create(OpCodes.Brfalse, missing));
            il.InsertBefore(ret, il.Create(OpCodes.Call, get));
            il.InsertBefore(ret, il.Create(OpCodes.Br, ret));
            il.InsertBefore(ret, missing);
            il.InsertBefore(ret, il.Create(OpCodes.Ldnull));
        }

        private static bool Calls(Instruction i, string type, string name)
        {
            var method = i.Operand as MethodReference;
            return method != null && method.DeclaringType.FullName == type && method.Name == name;
        }

        private static void SetFlagBefore(MethodDefinition method, Instruction next, FieldDefinition flag)
        {
            var il = method.Body.GetILProcessor();
            if (!flag.IsStatic) il.InsertBefore(next, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(next, il.Create(OpCodes.Ldc_I4_1));
            il.InsertBefore(next, il.Create(OpCodes.Volatile));
            il.InsertBefore(next, il.Create(flag.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, flag));
        }

        private static void GuardMenuLoop(MethodDefinition method, TypeDefinition tome, string pop)
        {
            // With an empty stack or a non-main root, popping cannot advance this loop.
            var body = method.Body;
            var start = body.Instructions.Single(i => Calls(i, tome.FullName, pop)).Previous;
            var back = body.Instructions.Single(i => i.Operand == start);
            Require(Calls(start, tome.FullName, "get_Instance") &&
                (back.OpCode == OpCodes.Brtrue_S || back.OpCode == OpCodes.Brfalse_S),
                "Unexpected menu unwind in " + method.Name);
            var il = body.GetILProcessor();
            var check = il.Create(OpCodes.Call, Method(tome, "get_Instance"));
            il.InsertBefore(start, check);
            il.InsertBefore(start, il.Create(OpCodes.Callvirt, Method(tome, "get_PreviousMenu")));
            il.InsertBefore(start, il.Create(OpCodes.Brfalse, back.Next));
            back.Operand = check;
        }

        private static void CancelAbandonedSync(ModuleDefinition mod)
        {
            var game = mod.GetType("Magicka.Game");
            var client = mod.GetType("Magicka.Network.NetworkClient");
            var manager = mod.GetType("Magicka.Network.NetworkManager");
            var tome = mod.GetType("Magicka.GameLogic.UI.Tome");
            var disposed = new FieldDefinition("magickaFixDisposed", FieldAttributes.Private, mod.TypeSystem.Boolean);
            var ending = new FieldDefinition("magickaFixEnding", FieldAttributes.Assembly | FieldAttributes.Static,
                mod.TypeSystem.Boolean);
            client.Fields.Add(disposed);
            game.Fields.Add(ending);

            // EndRun joins the loader before it disposes the network manager.
            // A host disconnect can also dispose the client while it is still current.
            var end = Method(game, "EndRun");
            var dispose = Method(client, "Dispose");
            SetFlagBefore(end, end.Body.Instructions.First(), ending);
            SetFlagBefore(dispose, dispose.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret), disposed);

            // Only the empty-queue back edge changes. Do not time out a slow host,
            // synthesize a sync ID or change the hot-join and packet handling paths.
            var body = Method(client, "Sync").Body;
            var sleep = body.Instructions.First(i => Calls(i, "System.Threading.Thread", "Sleep")).Previous;
            var retry = body.Instructions.Single(i => i.Operand == sleep);
            var leave = sleep.Previous;
            Require(leave.OpCode == OpCodes.Ret && retry.OpCode == OpCodes.Brfalse_S &&
                ((MethodReference)retry.Previous.Operand).Name == "get_Count" &&
                ((FieldReference)retry.Previous.Previous.Operand).Name == "mSyncPoints",
                "Unexpected client sync wait.");
            var il = body.GetILProcessor();
            var check = il.Create(OpCodes.Ldarg_0);
            il.InsertBefore(sleep, check);
            il.InsertBefore(sleep, il.Create(OpCodes.Volatile));
            il.InsertBefore(sleep, il.Create(OpCodes.Ldfld, disposed));
            il.InsertBefore(sleep, il.Create(OpCodes.Brtrue, leave));
            il.InsertBefore(sleep, il.Create(OpCodes.Volatile));
            il.InsertBefore(sleep, il.Create(OpCodes.Ldsfld, ending));
            il.InsertBefore(sleep, il.Create(OpCodes.Brtrue, leave));
            il.InsertBefore(sleep, il.Create(OpCodes.Call, Method(manager, "get_Instance")));
            il.InsertBefore(sleep, il.Create(OpCodes.Callvirt, Method(manager, "get_Interface")));
            il.InsertBefore(sleep, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(sleep, il.Create(OpCodes.Bne_Un, leave));
            retry.Operand = check;

            GuardMenuLoop(Method(manager, "OnConnectToServer"), tome, "PopMenuInstant");
            GuardMenuLoop(Method(manager, "EndSession"), tome, "PopMenuInstant");
            GuardMenuLoop(Method(manager, "EndSessionPopPreviousMenus"), tome, "PopPreviousMenu");
        }

        private static MethodDefinition ReleaseAsset(ModuleDefinition mod)
        {
            var shared = mod.GetType("Magicka.SharedContentManager");
            return Method(shared.NestedTypes.Single(t => t.Name == "CommonContentManager"), "Dec");
        }

        internal static bool HasCoopFixes(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
            {
                var client = mod.GetType("Magicka.Network.NetworkClient");
                var manager = mod.GetType("Magicka.Network.NetworkManager");
                var templates = mod.GetType("Magicka.GameLogic.Entities.CharacterTemplate");
                var sync = Method(client, "Sync").Body.Instructions;
                return ReleaseAsset(mod).Body.Instructions
                        .Count(i => Calls(i, "MagickaFix.Runtime", "ForgetReleasedLevel")) == 1 &&
                    Method(templates, "GetCachedTemplate").Body.Instructions
                        .Count(i => Calls(i, "MagickaFix.Runtime", "DeferredAvatar")) == 1 &&
                    sync.Any(i => i.OpCode == OpCodes.Ldfld && ((FieldReference)i.Operand).Name == "magickaFixDisposed") &&
                    sync.Any(i => i.OpCode == OpCodes.Ldsfld && ((FieldReference)i.Operand).Name == "magickaFixEnding") &&
                    new[] { "EndSession", "EndSessionPopPreviousMenus", "OnConnectToServer" }.All(name =>
                        Method(manager, name).Body.Instructions.Any(i =>
                            Calls(i, "Magicka.GameLogic.UI.Tome", "get_PreviousMenu") &&
                            i.Next.OpCode == OpCodes.Brfalse));
            }
        }

        internal static bool HasGeometryCleanup(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
            {
                var read = Method(mod.GetType("PolygonHead.Models.BiTreeModel"), "Read");
                var code = read.Body.Instructions;
                return code.Count(i => Calls(i, "PolygonHead.Models.BiTreeModel/RenderData", ".ctor")) == 3 &&
                    code.Count(i => Calls(i, "Microsoft.Xna.Framework.Graphics.Effect", "Dispose")) == 1 &&
                    code.Count(i => i.OpCode == OpCodes.Isinst && ((TypeReference)i.Operand).FullName ==
                        "PolygonHead.Effects.RenderDeferredEffect") == 1;
            }
        }

        // Each static tree is decoded from one inline effect. The three RenderData
        // objects copy its material and select their techniques in their constructor.
        // Draw uses a separate renderer effect. Finish a tree before reading the next.
        private static void StreamGeometry(ModuleDefinition mod)
        {
            const string treeName = "PolygonHead.Models.BiTreeModel";
            const string rootName = "PolygonHead.Models.BiTreeRootNode";
            const string dataName = treeName + "/RenderData";
            var tree = mod.GetType(treeName);
            var body = Method(tree, "Read").Body;
            var code = body.Instructions;
            var roots = tree.Fields.Single(f => f.Name == "mBiTrees");
            var channels = tree.Fields.Single(f => f.Name == "mRenderData");
            var rootCtor = (MethodReference)code.Single(i => Calls(i, rootName, ".ctor")).Operand;
            var dataCtor = (MethodReference)code.Single(i => Calls(i, dataName, ".ctor")).Operand;
            var data = dataCtor.DeclaringType;
            var effect = Method(mod.GetType(rootName), "get_Effect");
            var deferred = mod.GetType("PolygonHead.Effects.RenderDeferredEffect");
            var dispose = (MethodReference)Method(tree, "Dispose").Body.Instructions.Single(i =>
                Calls(i, "Microsoft.Xna.Framework.Graphics.Effect", "Dispose")).Operand;
            var allocated = code.Single(i => i.OpCode == OpCodes.Stfld && i.Operand == roots);
            Require(body.ExceptionHandlers.Count == 0 && body.Variables.Count == 6 &&
                body.Variables[0].VariableType == tree &&
                body.Variables[1].VariableType.FullName == "Microsoft.Xna.Framework.Graphics.GraphicsDevice" &&
                body.Variables.Skip(2).All(v => v.VariableType.MetadataType == MetadataType.Int32) &&
                allocated.Previous.OpCode == OpCodes.Newarr && allocated.Previous.Previous.OpCode == OpCodes.Ldloc_2 &&
                code.Single(i => i.OpCode == OpCodes.Stfld && i.Operand == channels)
                    .Previous.Previous.OpCode == OpCodes.Ldc_I4_3 &&
                rootCtor.Parameters.Count == 2 && dataCtor.Parameters.Count == 1 &&
                dataCtor.Parameters[0].ParameterType.FullName == rootName, "Unexpected tree reader.");

            // Preserve service resolution, the file count and the original root array.
            while (code[code.Count - 1] != allocated) code.RemoveAt(code.Count - 1);
            var il = body.GetILProcessor();
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Ldc_I4_3);
            il.Emit(OpCodes.Newarr, new ArrayType(data));
            il.Emit(OpCodes.Stfld, channels);
            for (int c = 0; c < 3; c++)
            {
                il.Emit(OpCodes.Ldloc_0);
                il.Emit(OpCodes.Ldfld, channels);
                il.Emit(OpCodes.Ldc_I4, c);
                il.Emit(OpCodes.Ldloc_2);
                il.Emit(OpCodes.Newarr, data);
                il.Emit(OpCodes.Stelem_Ref);
            }
            var root = new VariableDefinition(rootCtor.DeclaringType);
            var source = new VariableDefinition(deferred);
            body.Variables.Add(root);
            body.Variables.Add(source);
            var read = il.Create(OpCodes.Ldarg_0);
            var check = il.Create(OpCodes.Ldloc_3);
            var next = il.Create(OpCodes.Ldloc_3);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Stloc_3);
            il.Emit(OpCodes.Br, check);
            il.Append(read);
            il.Emit(OpCodes.Ldloc_1);
            il.Emit(OpCodes.Newobj, rootCtor);
            il.Emit(OpCodes.Stloc, root);
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Ldfld, roots);
            il.Emit(OpCodes.Ldloc_3);
            il.Emit(OpCodes.Ldloc, root);
            il.Emit(OpCodes.Stelem_Ref);
            for (int c = 0; c < 3; c++)
            {
                il.Emit(OpCodes.Ldloc_0);
                il.Emit(OpCodes.Ldfld, channels);
                il.Emit(OpCodes.Ldc_I4, c);
                il.Emit(OpCodes.Ldelem_Ref);
                il.Emit(OpCodes.Ldloc_3);
                il.Emit(OpCodes.Ldloc, root);
                il.Emit(OpCodes.Newobj, dataCtor);
                il.Emit(OpCodes.Stelem_Ref);
            }
            il.Emit(OpCodes.Ldloc, root);
            il.Emit(OpCodes.Callvirt, effect);
            il.Emit(OpCodes.Isinst, deferred);
            il.Emit(OpCodes.Stloc, source);
            il.Emit(OpCodes.Ldloc, source);
            il.Emit(OpCodes.Brfalse, next);
            il.Emit(OpCodes.Ldloc, source);
            il.Emit(OpCodes.Callvirt, dispose);
            il.Append(next);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc_3);
            il.Append(check);
            il.Emit(OpCodes.Ldloc_2);
            il.Emit(OpCodes.Blt, read);
            il.Emit(OpCodes.Ldloc_0);
            il.Emit(OpCodes.Ret);
        }

        // The game recreates these pools unconditionally in PlayState.Initialize.
        // Only the idle lists are eligible. Leave active rails, shared meshes, live
        // entities and the size / order of gameplay preloads alone.
        private static readonly string[] ChapterPools = {
            "Spells.LightningBolt", "Spells.Railgun", "Spells.ArcaneBlast",
            "Spells.ArcaneBlade", "Spells.IceBlade", "Spells.UnderGroundAttack",
            "Entities.SpellMine", "Spells.IceSpikes", "Entities.TeslaField",
            "Entities.Shield", "Entities.Barrier", "Entities.Abilities.SpecialAbilities.WaveEntity",
            "Entities.SprayEntity", "Entities.Dispenser", "Entities.Gib"
        };

        private static MethodDefinition AddPoolClear(ModuleDefinition mod, TypeDefinition owner)
        {
            var init = Method(owner, "InitializeCache");
            var store = init.Body.Instructions.Single(i => i.OpCode == OpCodes.Stsfld &&
                ((FieldReference)i.Operand).FieldType is GenericInstanceType &&
                ((GenericInstanceType)((FieldReference)i.Operand).FieldType).GenericArguments.First() == owner &&
                ((FieldReference)i.Operand).Name.EndsWith("Cache", StringComparison.Ordinal));
            var pool = (FieldReference)store.Operand;
            var container = ((GenericInstanceType)pool.FieldType).ElementType.FullName;
            Require((container == "System.Collections.Generic.List`1" ||
                    container == "System.Collections.Generic.Queue`1") &&
                    store.Previous.OpCode == OpCodes.Newobj, "Unexpected pool in " + owner.FullName);

            // Keep access to each private field inside its declaring class.
            var clear = new MethodDefinition("MagickaFixClearIdle", MethodAttributes.Assembly |
                MethodAttributes.Static | MethodAttributes.HideBySig, mod.TypeSystem.Void);
            owner.Methods.Add(clear);
            var il = clear.Body.GetILProcessor();
            var ret = il.Create(OpCodes.Ret);
            il.Emit(OpCodes.Ldsfld, pool);
            il.Emit(OpCodes.Brfalse, ret);
            il.Emit(OpCodes.Ldsfld, pool);
            il.Emit(OpCodes.Callvirt, new MethodReference("Clear", mod.TypeSystem.Void, pool.FieldType)
                { HasThis = true });
            il.Append(ret);
            return clear;
        }

        private static void ChapterCleanup(ModuleDefinition mod, TypeDefinition runtime)
        {
            var play = mod.GetType("Magicka.GameLogic.GameStates.PlayState");
            var blur = mod.GetType("Magicka.Graphics.Effects.RadialBlur");
            var start = Method(play, "Initialize").Body.Instructions;
            var count = start.Single(i => Calls(i, blur.FullName, "InitializeCache")).Previous;
            var get = Method(blur, "GetRadialBlur").Body.Instructions;
            Require(count.OpCode == OpCodes.Ldc_I4_S && (sbyte)count.Operand == 16 &&
                get.Any(i => Calls(i, blur.FullName, ".ctor")) &&
                get.Any(i => i.OpCode == OpCodes.Ldsfld && ((FieldReference)i.Operand).Name == "mCache"),
                "Unexpected radial blur pool.");
            // Keep the original empty-pool constructor and OnRemove reuse path.
            count.OpCode = OpCodes.Ldc_I4_0;
            count.Operand = null;

            var dispose = Method(blur, "DisposeCache").Body;
            var release = dispose.Instructions.Single(i =>
                Calls(i, "Microsoft.Xna.Framework.Graphics.Effect", "Dispose"));
            Require(release.OpCode == OpCodes.Callvirt &&
                ((MethodReference)release.Previous.Operand).Name == "get_Item",
                "Unexpected radial blur disposal.");
            var il = dispose.GetILProcessor();
            var item = new VariableDefinition(blur);
            dispose.Variables.Add(item);
            il.InsertBefore(release, il.Create(OpCodes.Dup));
            il.InsertBefore(release, il.Create(OpCodes.Stloc, item));
            foreach (string name in new[] { "mVertices", "mIndices", "mDeclaration" })
            {
                il.InsertBefore(release, il.Create(OpCodes.Ldloc, item));
                il.InsertBefore(release, il.Create(OpCodes.Ldfld, blur.Fields.Single(f => f.Name == name)));
            }
            release.OpCode = OpCodes.Call;
            release.Operand = mod.ImportReference(Method(runtime, "DisposeRadialBlur"));
            il.InsertBefore(dispose.Instructions.Last(), il.Create(OpCodes.Call, AddPoolClear(mod, blur)));

            var retire = new MethodDefinition("MagickaFixReleaseIdlePools", MethodAttributes.Private |
                MethodAttributes.HideBySig, mod.TypeSystem.Void);
            play.Methods.Add(retire);
            var body = retire.Body.GetILProcessor();
            var end = body.Create(OpCodes.Ret);
            body.Emit(OpCodes.Ldarg_0);
            body.Emit(OpCodes.Ldsfld, play.Fields.Single(f => f.Name == "sRecentPlayState"));
            body.Emit(OpCodes.Bne_Un, end);
            foreach (string name in ChapterPools)
            {
                var type = mod.GetType("Magicka.GameLogic." + name);
                Require(type != null && start.Count(i => Calls(i, type.FullName, "InitializeCache")) == 1,
                    "Unexpected chapter cache " + name);
                body.Emit(OpCodes.Call, AddPoolClear(mod, type));
            }
            body.Append(end);
            var shutdown = Method(play, "Dispose").Body;
            var gc = shutdown.Instructions.Single(i => Calls(i, "System.GC", "Collect"));
            Require(shutdown.Instructions.Single(i => Calls(i, "Magicka.GameLogic.Entities.EntityManager",
                "Clear")).Offset < gc.Offset, "Unexpected entity cleanup order.");
            il = shutdown.GetILProcessor();
            il.InsertBefore(gc, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(gc, il.Create(OpCodes.Call, retire));
        }

        static void LoadContentEffects(ModuleDefinition mod, TypeDefinition runtime)
        {
            var load = mod.ImportReference(Method(runtime, "LoadShader"));
            var names = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var method in mod.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
            foreach (var instruction in method.Body.Instructions)
            {
                var call = instruction.Operand as GenericInstanceMethod;
                if (call == null || call.Name != "Load" || call.GenericArguments.Count != 1 ||
                    call.GenericArguments[0].FullName != "Microsoft.Xna.Framework.Graphics.Effect") continue;
                string name = instruction.Previous.Operand as string;
                Require(instruction.OpCode == OpCodes.Callvirt &&
                    call.DeclaringType.FullName == "Microsoft.Xna.Framework.Content.ContentManager" &&
                    instruction.Previous.OpCode == OpCodes.Ldstr && name != null &&
                    name.StartsWith("Shaders/", StringComparison.OrdinalIgnoreCase) && names.Add(name),
                    "Unexpected shader load.");
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = load;
            }
            var supported = Method(runtime.Module.GetType("MagickaFix.ContentEffects"), ".cctor")
                .Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr).Select(i => "Shaders/" + (string)i.Operand);
            Require(names.Count == 25 && names.SetEquals(supported), "Unexpected shader catalog.");
        }

        // Only the local dummy is cloned from a content asset. Reuse its
        // template on reset so the camera stays in the same pool as the models.
        static void ResetLocalDummy(ModuleDefinition mod, TypeDefinition runtime)
        {
            var manager = mod.GetType("PolygonHead.RenderManager");
            var dummy = mod.GetType("PolygonHead.Effects.DummyEffect");
            var reset = Method(manager, "OnGraphicsDeviceReset").Body.Instructions;
            var create = reset.Single(i => i.OpCode == OpCodes.Newobj &&
                i.Next.OpCode == OpCodes.Stfld && ((FieldReference)i.Next.Operand).Name == "mLocalDummy");
            var original = (MethodReference)create.Operand;
            Require(original.DeclaringType == dummy && original.Parameters.Count == 2 &&
                original.Parameters[1].ParameterType.FullName == "Microsoft.Xna.Framework.Graphics.EffectPool",
                "Unexpected local dummy recreation.");
            var clone = dummy.Methods.Single(m => m.IsConstructor && m.Parameters.Count == 2 &&
                m.Parameters[1].ParameterType.FullName == "Microsoft.Xna.Framework.Graphics.Effect");
            var factory = new MethodDefinition("MagickaFixLocalDummy", MethodAttributes.Private |
                MethodAttributes.Static | MethodAttributes.HideBySig, dummy);
            manager.Methods.Add(factory);
            foreach (var p in original.Parameters) factory.Parameters.Add(new ParameterDefinition(p.ParameterType));
            var source = new VariableDefinition(clone.Parameters[1].ParameterType);
            factory.Body.Variables.Add(source);
            var il = factory.Body.GetILProcessor();
            var legacy = il.Create(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, mod.ImportReference(Method(runtime, "LocalDummy")));
            il.Emit(OpCodes.Stloc, source);
            il.Emit(OpCodes.Ldloc, source);
            il.Emit(OpCodes.Brfalse, legacy);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, source);
            il.Emit(OpCodes.Newobj, clone);
            il.Emit(OpCodes.Ret);
            il.Append(legacy);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Newobj, original);
            il.Emit(OpCodes.Ret);
            create.OpCode = OpCodes.Call;
            create.Operand = factory;
        }

        internal static bool HasContentEffects(string exe, string render)
        {
            using (var game = ModuleDefinition.ReadModule(exe))
            using (var graphics = ModuleDefinition.ReadModule(render))
            {
                var manager = graphics.GetType("PolygonHead.RenderManager");
                return Method(manager, "OnGraphicsDeviceReset").Body.Instructions.Any(i =>
                        Calls(i, manager.FullName, "MagickaFixLocalDummy")) &&
                    game.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
                        .SelectMany(m => m.Body.Instructions).Count(i =>
                            Calls(i, "MagickaFix.Runtime", "LoadShader")) == 25;
            }
        }

        internal static bool HasEffectFactory(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
            {
                var factory = mod.GetType("MagickaFix.EffectFactory");
                return factory != null && Method(mod.GetType("MagickaFix.Runtime"), "GetTemplate")
                    .Body.Instructions.Any(i => Calls(i, factory.FullName, "Create")) &&
                    Method(factory, "CreateWith").Body.Instructions.Any(i =>
                        Calls(i, factory.FullName, "TryCreate"));
            }
        }

        internal static bool HasChapterCleanup(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
            {
                var play = mod.GetType("Magicka.GameLogic.GameStates.PlayState");
                var blur = mod.GetType("Magicka.Graphics.Effects.RadialBlur");
                var retire = play.Methods.SingleOrDefault(m => m.Name == "MagickaFixReleaseIdlePools");
                return retire != null && retire.Body.Instructions.Count(i => i.OpCode == OpCodes.Call &&
                    ((MethodReference)i.Operand).Name == "MagickaFixClearIdle") == ChapterPools.Length &&
                    Method(play, "Dispose").Body.Instructions.Any(i =>
                        Calls(i, play.FullName, retire.Name) && Calls(i.Next, "System.GC", "Collect")) &&
                    Method(play, "Initialize").Body.Instructions.Any(i =>
                        Calls(i, blur.FullName, "InitializeCache") && i.Previous.OpCode == OpCodes.Ldc_I4_0) &&
                    Method(blur, "DisposeCache").Body.Instructions.Any(i =>
                        Calls(i, "MagickaFix.Runtime", "DisposeRadialBlur"));
            }
        }

        internal static bool HasModelCleanup(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
            {
                var release = ReleaseAsset(mod);
                var common = release.DeclaringType;
                return Method(common, "Load").Body.Instructions
                        .Count(i => Calls(i, "MagickaFix.Runtime", "RecordAsset")) == 1 &&
                    release.Body.Instructions.Count(i => Calls(i, "MagickaFix.Runtime", "ReleaseAsset")) == 1 &&
                    Method(common, "Unload").Body.Instructions
                        .Count(i => Calls(i, "MagickaFix.Runtime", "FinishUnload")) == 1;
            }
        }

        private static void AttachLevelCleanup(ModuleDefinition mod, TypeDefinition runtime)
        {
            var release = ReleaseAsset(mod);
            var common = release.DeclaringType;
            var entry = common.NestedTypes.Single(t => t.Name == "ReferencedAsset");
            var record = new FieldDefinition("magickaFixRead", FieldAttributes.Assembly, mod.TypeSystem.Object);
            var pending = new FieldDefinition("magickaFixReleased", FieldAttributes.Private, mod.TypeSystem.Object);
            entry.Fields.Add(record);
            common.Fields.Add(pending);

            // Give each XNB its own recording callback. Cache hits do not start a new read.
            var load = Method(common, "Load").Body;
            var read = load.Instructions.Single(i =>
                Calls(i, "Microsoft.Xna.Framework.Content.ContentManager", "ReadAsset"));
            Require(read.Previous.OpCode == OpCodes.Ldnull && load.Variables[0].VariableType == entry,
                "Unexpected shared asset reader.");
            var reader = load.GetILProcessor();
            read.Previous.OpCode = OpCodes.Ldarg_0;
            reader.InsertBefore(read, reader.Create(OpCodes.Ldloc_0));
            reader.InsertBefore(read, reader.Create(OpCodes.Ldflda, record));
            reader.InsertBefore(read, reader.Create(OpCodes.Call, mod.ImportReference(Method(runtime, "RecordAsset"))));

            // Dec releases children first. Both paths at count zero (including plain
            // XNA Model without IDisposable) join just before the dictionary removal.
            var body = release.Body;
            var dispose = body.Instructions.Single(i => i.OpCode == OpCodes.Callvirt &&
                Calls(i, "System.IDisposable", "Dispose"));
            var asset = dispose.Previous.Previous;
            var skip = body.Instructions.Single(i => i.Operand == dispose.Next);
            Require(dispose.Previous.OpCode == OpCodes.Isinst && asset.OpCode == OpCodes.Ldfld &&
                ((FieldReference)asset.Operand).Name == "Asset" && asset.Previous.OpCode == OpCodes.Ldarg_1 &&
                dispose.Next.OpCode == OpCodes.Ldarg_0 && skip.OpCode == OpCodes.Brfalse_S,
                "Unexpected shared asset disposal.");
            var level = mod.GetType("Magicka.Levels.LevelModel");
            var model = Method(level, "get_Model");
            Require(model.ReturnType.FullName == "PolygonHead.Models.BiTreeModel", "Unexpected level model.");
            var local = new VariableDefinition(level);
            body.Variables.Add(local);
            foreach (var i in body.Instructions)
                if (i.OpCode == OpCodes.Brtrue_S) i.OpCode = OpCodes.Brtrue;
            var il = body.GetILProcessor();
            var next = dispose.Next;
            var join = il.Create(OpCodes.Ldarg_1);
            skip.Operand = join;
            il.InsertBefore(next, il.Create(OpCodes.Ldarg_1));
            il.InsertBefore(next, il.Create(OpCodes.Ldfld, (FieldReference)asset.Operand));
            il.InsertBefore(next, il.Create(OpCodes.Isinst, level));
            il.InsertBefore(next, il.Create(OpCodes.Stloc, local));
            il.InsertBefore(next, il.Create(OpCodes.Ldloc, local));
            il.InsertBefore(next, il.Create(OpCodes.Brfalse, join));
            il.InsertBefore(next, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(next, il.Create(OpCodes.Ldflda, pending));
            il.InsertBefore(next, il.Create(OpCodes.Ldloc, local));
            il.InsertBefore(next, il.Create(OpCodes.Ldloc, local));
            il.InsertBefore(next, il.Create(OpCodes.Callvirt, model));
            il.InsertBefore(next, il.Create(OpCodes.Call, mod.ImportReference(Method(runtime, "ForgetReleasedLevel"))));
            il.InsertBefore(next, join);
            il.InsertBefore(next, il.Create(OpCodes.Ldfld, (FieldReference)asset.Operand));
            il.InsertBefore(next, il.Create(OpCodes.Ldarg_1));
            il.InsertBefore(next, il.Create(OpCodes.Ldfld, record));
            il.InsertBefore(next, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(next, il.Create(OpCodes.Ldflda, pending));
            il.InsertBefore(next, il.Create(OpCodes.Call, mod.ImportReference(Method(runtime, "ReleaseAsset"))));

            // Sweep once per unload, after all recursive decrements have completed.
            var unload = Method(common, "Unload").Body;
            var end = unload.Instructions.Single(i => i.OpCode == OpCodes.Ret);
            Require(end.Next == null, "Unexpected shared unload return.");
            var done = unload.GetILProcessor();
            end.OpCode = OpCodes.Ldarg_0;
            done.Append(done.Create(OpCodes.Ldarg_0));
            done.Append(done.Create(OpCodes.Ldflda, pending));
            done.Append(done.Create(OpCodes.Call, mod.ImportReference(Method(runtime, "FinishUnload"))));
            done.Append(done.Create(OpCodes.Ret));
        }

        internal static bool HasDisplay(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
                return Method(mod.GetType("Magicka.Game"), "Initialize").Body.Instructions
                    .Count(i => Calls(i, "MagickaFix.Display", "AttachWindow")) == 1;
        }

        private static void AttachDisplay(ModuleDefinition mod, TypeDefinition display)
        {
            var game = mod.GetType("Magicka.Game");
            var form = game.Fields.Single(f => f.Name == "mForm");
            var graphics = game.Fields.Single(f => f.Name == "mGraphics");
            var body = Method(game, "Initialize").Body;
            var load = body.Instructions.Single(i => Calls(i, "Magicka.Storage.SaveManager", "LoadSettings"));
            var apply = body.Instructions.Single(i => Calls(i, graphics.FieldType.FullName, "ApplyChanges"));
            var attach = Method(display, "AttachWindow");
            Require(load.Offset < apply.Offset && load.OpCode == OpCodes.Callvirt &&
                attach.IsStatic && attach.ReturnType.FullName == "System.Void" &&
                attach.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(
                    new[] { form.FieldType.FullName, graphics.FieldType.FullName }),
                "Unexpected display initialization.");
            var il = body.GetILProcessor();
            var next = load.Next;
            il.InsertBefore(next, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(next, il.Create(OpCodes.Ldfld, form));
            il.InsertBefore(next, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(next, il.Create(OpCodes.Ldfld, graphics));
            il.InsertBefore(next, il.Create(OpCodes.Call, mod.ImportReference(attach)));
        }

        private static void BoundRetryDelay(ModuleDefinition mod, TypeDefinition helper)
        {
            var instance = mod.GetType("GameSparks.Core.GSInstance");
            var body = Method(instance, "ComputeSleepPeriod").Body;
            var pow = body.Instructions.Single(i => Calls(i, "System.Math", "Pow"));
            var min = body.Instructions.Single(i => Calls(i, "System.Math", "Min"));
            Require(pow.Previous.OpCode == OpCodes.Conv_R8 && pow.Previous.Previous.OpCode == OpCodes.Ldarg_1 &&
                pow.Previous.Previous.Previous.OpCode == OpCodes.Ldc_R8 &&
                (double)pow.Previous.Previous.Previous.Operand == 2.0 &&
                pow.Next.OpCode == OpCodes.Conv_I4 && pow.Next.Next.OpCode == OpCodes.Mul &&
                pow.Next.Next.Next == min && Calls(min.Next, "System.Random", "Next"),
                "Unexpected GameSparks retry calculation.");

            // Keep the maximum, base and attempt on the stack. Replace only the
            // overflowing expression, leaving the SDK's scheduling policy in place.
            var il = body.GetILProcessor();
            var exponent = pow.Previous;
            var factor = exponent.Previous.Previous;
            var narrow = pow.Next;
            var multiply = narrow.Next;
            foreach (var instruction in new[] { factor, exponent, pow, narrow, multiply })
                il.Remove(instruction);
            min.Operand = mod.ImportReference(Method(helper, "DelayCeiling"));
        }

        private static void HandleBindFailure(ModuleDefinition mod, TypeDefinition helper)
        {
            var type = mod.GetType("SuperSocket.ClientEngine.ConnectAsyncExtension");
            var replacement = mod.ImportReference(Method(helper, "Connect"));
            foreach (string name in new[] { "OnGetHostAddresses", "SocketConnectCompleted" })
            {
                var call = Method(type, name).Body.Instructions.Single(i =>
                    Calls(i, "System.Net.Sockets.Socket", "ConnectAsync"));
                Require(call.OpCode == OpCodes.Callvirt && call.Next.OpCode == OpCodes.Brtrue_S &&
                    Calls(call.Next.Next.Next.Next, type.FullName, "SocketConnectCompleted"),
                    "Missing synchronous socket completion path.");
                call.OpCode = OpCodes.Call;
                call.Operand = replacement;
            }
        }

        private const string Session = "SuperSocket.ClientEngine.SslStreamTcpSession";
        private const string Tcp = "SuperSocket.ClientEngine.TcpClientSession";

        internal static bool HasSocketCleanup(string file)
        {
            using (var mod = ModuleDefinition.ReadModule(file))
                return Method(mod.GetType(Session), "OnGetSocket").Body.Instructions
                    .Any(i => Calls(i, Tcp, "EnsureSocketClosed"));
        }

        private static void CloseFailedSocket(ModuleDefinition mod)
        {
            var body = Method(mod.GetType(Session), "OnGetSocket").Body;
            var code = body.Instructions;
            var getter = code.Single(i => Calls(i, "SuperSocket.ClientEngine.ClientSession", "get_Client"));
            var store = code.Single(i => i.OpCode == OpCodes.Stfld &&
                ((FieldReference)i.Operand).Name == "m_SslStream");
            var handler = body.ExceptionHandlers.Single(h => h.HandlerType == ExceptionHandlerType.Catch);
            var close = mod.GetType(Tcp).Methods.Single(m => m.Name == "EnsureSocketClosed" &&
                m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.Net.Sockets.Socket");
            Require(Calls(getter.Next, "System.Net.Sockets.NetworkStream", ".ctor") &&
                handler.HandlerStart.OpCode == OpCodes.Stloc_0 && handler.TryStart.Offset <= getter.Offset &&
                getter.Offset < store.Offset && store.Offset < handler.TryEnd.Offset &&
                close.ReturnType.FullName == "System.Boolean", "Unexpected GameSparks stream setup.");

            // Remember this attempt's socket only until the stream has been assigned.
            // On failure the SDK's own cleanup must run before an error callback can reconnect.
            var pending = new VariableDefinition(close.Parameters[0].ParameterType);
            body.Variables.Add(pending);
            body.InitLocals = true;
            var il = body.GetILProcessor();
            var create = getter.Next;
            il.InsertBefore(create, il.Create(OpCodes.Dup));
            il.InsertBefore(create, il.Create(OpCodes.Stloc, pending));
            var ready = store.Next;
            il.InsertBefore(ready, il.Create(OpCodes.Ldnull));
            il.InsertBefore(ready, il.Create(OpCodes.Stloc, pending));

            // Leave existing error notifications and the established stream's read path intact.
            var report = handler.HandlerStart.Next;
            il.InsertBefore(report, il.Create(OpCodes.Ldloc, pending));
            il.InsertBefore(report, il.Create(OpCodes.Brfalse, report));
            il.InsertBefore(report, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(report, il.Create(OpCodes.Ldloc, pending));
            il.InsertBefore(report, il.Create(OpCodes.Call, close));
            il.InsertBefore(report, il.Create(OpCodes.Pop));
        }

        internal static void Stage(string source, string dest)
        {
            foreach (string file in Originals) CheckSource(file, Hash(Path.Combine(source, file)));
            var helper = Path.Combine(dest, Runtime);
            using (Stream payload = typeof(Rewrite).Assembly.GetManifestResourceStream(Runtime))
            {
                if (payload == null)
                    File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Runtime), helper);
                else
                    using (var output = File.Open(helper, FileMode.CreateNew, FileAccess.Write))
                        payload.CopyTo(output);
            }
            Require(HasEffectFactory(helper), "Effect factory verification failed.");
            using (var library = AssemblyDefinition.ReadAssembly(helper))
            using (var resolver = new DefaultAssemblyResolver())
            {
                resolver.AddSearchDirectory(source);
                resolver.AddSearchDirectory(dest);
                var runtime = library.MainModule.GetType("MagickaFix.Runtime");
                var reconnect = library.MainModule.GetType("MagickaFix.Reconnect");
                foreach (string name in Originals)
                {
                    var path = Path.Combine(dest, name);
                    ModuleAttributes attributes;
                    using (var asm = AssemblyDefinition.ReadAssembly(Path.Combine(source, name),
                        new ReaderParameters { AssemblyResolver = resolver }))
                    {
                        var mod = asm.MainModule;
                        attributes = mod.Attributes;
                        Require(!asm.Name.HasPublicKey && mod.Runtime == TargetRuntime.Net_2_0 &&
                            mod.Architecture == TargetArchitecture.I386, "Expected unsigned .NET 2.0 x86 assembly.");
                        if (name == Exe)
                        {
                            DeferAvatars(mod, runtime);
                            AttachLevelCleanup(mod, runtime);
                            ChapterCleanup(mod, runtime);
                            LoadContentEffects(mod, runtime);
                            CancelAbandonedSync(mod);
                            AttachDisplay(mod, library.MainModule.GetType("MagickaFix.Display"));
                        }
                        else if (name == Api)
                            BoundRetryDelay(mod, reconnect);
                        else if (name == Transport)
                        {
                            HandleBindFailure(mod, reconnect);
                            CloseFailedSocket(mod);
                        }
                        else
                        {
                            var factory = mod.ImportReference(Method(runtime, "GetTemplate"));
                            if (name == Animation)
                                CacheEffect(mod.GetType("XNAnimation.Effects.SkinnedModelBasicEffect"), factory);
                            else
                            {
                                StreamGeometry(mod);
                                ResetLocalDummy(mod, runtime);
                                PrepareRenderer(mod, runtime);
                                foreach (string effect in RendererConstructors)
                                    CacheEffect(mod.GetType("PolygonHead.Effects." + effect), factory);
                            }
                        }
                        asm.Write(path);
                    }
                    if (name == Exe)
                    {
                        CheckLaa(path, true);
                        Require(CheckLaa(path, false), "LAA verification failed.");
                        Require(HasDisplay(path), "Display hook verification failed.");
                        Require(HasCoopFixes(path), "Co-op hook verification failed.");
                        Require(HasChapterCleanup(path), "Chapter cleanup verification failed.");
                        Require(HasModelCleanup(path), "Model cleanup verification failed.");
                    }
                    if (name == Render)
                    {
                        Require(HasGeometryCleanup(path), "Level geometry verification failed.");
                        Require(HasRendererEffects(path), "Renderer effect verification failed.");
                    }
                    if (name == Transport)
                        Require(HasSocketCleanup(path), "Socket cleanup verification failed.");
                    using (var check = AssemblyDefinition.ReadAssembly(path))
                    {
                        var mod = check.MainModule;
                        Require(mod.Runtime == TargetRuntime.Net_2_0 &&
                            mod.AssemblyReferences.Any(a => a.Name == "MagickaFix") &&
                            mod.AssemblyReferences.All(a => a.Name != "mscorlib" || a.Version.Major <= 2) &&
                            mod.Attributes == attributes, "Unexpected CLR dependencies or architecture.");
                    }
                }
                Require(HasContentEffects(Path.Combine(dest, Exe), Path.Combine(dest, Render)),
                    "Shared shader verification failed.");
            }
        }
    }
}
