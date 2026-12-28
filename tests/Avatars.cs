using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Microsoft.Xna.Framework.Content;

// Exercise the rewritten methods under CLR 2 using synthetic profile and level objects.
// Never invoke the entry point, join a session or read an actual profile.
class Avatars
{
    sealed class Content : ContentManager
    {
        private sealed class Services : IServiceProvider
        {
            public object GetService(Type type) { return null; }
        }
        public List<string> Loads = new List<string>();
        public Content() : base(new Services()) { }
        public override T Load<T>(string path)
        {
            Loads.Add(path);
            return (T)Blank(typeof(T));
        }
    }

    const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static object Blank(Type t) { return FormatterServices.GetUninitializedObject(t); }
    static void Assert(bool ok, string name) { if (!ok) throw new Exception(name); }

    static void Test()
    {
        Assembly game = Assembly.LoadFrom(Path.GetFullPath("Magicka.exe"));
        Type host = game.GetType("Magicka.Game", true);
        object dummy = Blank(host);
        GC.SuppressFinalize(dummy);
        host.GetProperty("Content").SetValue(dummy, new Content(), null);
        host.GetField("mSingelton", All).SetValue(null, dummy);
        Type profile = game.GetType("Magicka.GameLogic.Profile", true);
        Type avatar = profile.GetNestedType("PlayableAvatar", All);
        Type level = game.GetType("Magicka.GameLogic.GameStates.PlayState", true);
        Type net = game.GetType("Magicka.Network.NetworkManager", true);
        Type templates = game.GetType("Magicka.GameLogic.Entities.CharacterTemplate", true);
        object playerProfile = Blank(profile);
        FieldInfo playables = profile.GetField("mPlayables", All);
        IDictionary names = (IDictionary)Activator.CreateInstance(playables.FieldType);
        foreach (string name in new[] { "wizard", "wizard_test", "unused" })
        {
            object slot = Blank(avatar);
            avatar.GetField("TypeName", All).SetValue(slot, name);
            names.Add(name, slot);
        }
        playables.SetValue(playerProfile, names);
        profile.GetField("sSingelton", All).SetValue(null, playerProfile);
        FieldInfo network = net.GetField("sSingelton", All);
        network.SetValue(null, Blank(net));
        object state = Blank(level);
        level.GetField("sRecentPlayState", All).SetValue(null, state);
        MethodInfo init = templates.GetMethod("InitialisePlayerAvatarCache", All);
        MethodInfo get = templates.GetMethod("GetCharacterTemplate", All);
        object previous = null;
        for (int i = 0; i < 3; i++)
        {
            // For an uninitialized network singleton IsOffline returns false.
            if (i == 2) network.SetValue(null, null);
            using (Content content = new Content())
            {
                level.GetField("mContent", All).SetValue(state, content);
                init.Invoke(null, new object[] { state });
                Assert(content.Loads.Count == (i < 2 ? 1 : 3), "Unexpected preload count");
                Assert(content.Loads.Contains("Data/Characters/wizard"), "Default avatar missing");
                object[] key = { "wizard_test" };
                object selected = get.Invoke(null, key);
                Assert(selected != null && selected != previous, "Reused a previous level's avatar");
                Assert(get.Invoke(null, key) == selected, "No cache hit");
                previous = selected;
                bool rejected = false;
                try { get.Invoke(null, new object[] { "unknown" }); }
                catch (TargetInvocationException e) { rejected = e.InnerException is KeyNotFoundException; }
                Assert(rejected, "Unlisted avatar allowed");
                Assert(content.Loads.Contains("Data/Characters/wizard_test") &&
                    content.Loads.Count == (i < 2 ? 2 : 3), "Unexpected extra content loads");
            }
        }
        Console.WriteLine("EXE OK: offline, repeat lookup, level reset, unknown key, non-offline preload");
    }

    static int Main()
    {
        try { Test(); return 0; }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
