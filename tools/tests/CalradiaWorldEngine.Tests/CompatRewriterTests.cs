using System;
using System.IO;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Compat;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;
using MethodAttributes = Mono.Cecil.MethodAttributes;
using TypeAttributes = Mono.Cecil.TypeAttributes;
using ParameterAttributes = Mono.Cecil.ParameterAttributes;

// A tiny stand-in for the game's model stack and an API that "lost" a member, compiled into this test assembly. The fixture
// mod (built below with Cecil, as an old mod's DLL would be) derives from it and calls the lost member.
namespace CweFakeGame
{
    public abstract class GameModel { }

    public abstract class MBGameModel<T> : GameModel where T : GameModel
    {
        public T BaseModel { get; private set; }
        public void Initialize(T baseModel) { BaseModel = baseModel; }
    }

    public abstract class SimModel : MBGameModel<SimModel>
    {
        public abstract int Hit(int damage, float scale);   // "added in 1.5.7": the fixture mod lacks it
        public abstract string Name();                      // the fixture mod implements this one
        public abstract void Touch(ref int x);              // "added", with a by-ref parameter
        public abstract double Weight();                    // "added", value type default when no base model
    }

    public class DefaultSimModel : SimModel
    {
        public override int Hit(int damage, float scale) => damage * 10;
        public override string Name() => "native";
        public override void Touch(ref int x) => x += 1;
        public override double Weight() => 2.5;
    }

    public static class Api
    {
        public static int NewCall(int a, int b) => a * 100 + b;   // 1.5.7's replacement for the removed OldCall(int)
    }

    public static class Shims
    {
        public static int OldCall(int a) => Api.NewCall(a, 7);
    }
}

namespace CalradiaWorldEngine.Tests
{
    /// <summary>CalradiaWorldEngine.Compat's rewriter (relay GO 12-06): a removed call is redirected, a missing abstract
    /// member is added and forwards to the model under it, an unchanged hash reuses the rewrite, and every failure loads the
    /// original. The rewritten fixture is loaded and run, so the IL is proven by execution, not by inspection.</summary>
    public class CompatRewriterTests : IDisposable
    {
        private const string OldCall = "System.Int32 CweFakeGame.Api::OldCall(System.Int32)";
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "cwe_compat_test_" + Guid.NewGuid().ToString("N"));
        private static string Here => Path.GetDirectoryName(typeof(CweFakeGame.SimModel).Assembly.Location);

        public CompatRewriterTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        /// <summary>An old mod's DLL: Mod.MyModel derives from SimModel but has only Name(); Mod.User calls the lost Api.OldCall.</summary>
        private string BuildFixtureMod(string asmName, string file = "FixtureMod.dll")
        {
            var asm = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(asmName, new Version(1, 0)), asmName, ModuleKind.Dll);
            ModuleDefinition m = asm.MainModule;
            TypeReference simModel = m.ImportReference(typeof(CweFakeGame.SimModel));

            var model = new TypeDefinition("Mod", "MyModel", TypeAttributes.Public | TypeAttributes.Class, simModel);
            var ctor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, m.TypeSystem.Void);
            ILProcessor il = ctor.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, m.ImportReference(typeof(CweFakeGame.SimModel).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null)));
            il.Emit(OpCodes.Ret);
            model.Methods.Add(ctor);
            var name = new MethodDefinition("Name", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig, m.TypeSystem.String);
            il = name.Body.GetILProcessor(); il.Emit(OpCodes.Ldstr, "mod"); il.Emit(OpCodes.Ret);
            model.Methods.Add(name);
            m.Types.Add(model);

            var user = new TypeDefinition("Mod", "User", TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract | TypeAttributes.Sealed, m.TypeSystem.Object);
            var use = new MethodDefinition("Use", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, m.TypeSystem.Int32);
            use.Parameters.Add(new ParameterDefinition("a", ParameterAttributes.None, m.TypeSystem.Int32));
            var lost = new MethodReference("OldCall", m.TypeSystem.Int32, m.ImportReference(typeof(CweFakeGame.Api)));
            lost.Parameters.Add(new ParameterDefinition(m.TypeSystem.Int32));
            il = use.Body.GetILProcessor(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, lost); il.Emit(OpCodes.Ret);
            user.Methods.Add(use);
            m.Types.Add(user);

            string path = Path.Combine(_dir, file);
            asm.Write(path);
            return path;
        }

        private static RewriteTarget Target(string dll, string hash, bool redirect = true, bool forward = true)
        {
            var t = new RewriteTarget { Module = "Fixture", DllName = Path.GetFileName(dll), Sha256 = hash };
            if (redirect) t.Redirects.Add(new CallRedirect { From = OldCall, ShimType = "CweFakeGame.Shims", ShimMethod = "OldCall" });
            if (forward) t.Forwards.Add(new AbstractForward { RootType = "CweFakeGame.SimModel" });
            return t;
        }

        private static byte[] Rewrite(string dll, RewriteTarget t) =>
            RewriteEngine.Rewrite(dll, t, typeof(CweFakeGame.SimModel).Assembly.Location, new[] { Here }, out _);

        private static Assembly LoadRewritten(byte[] bytes)
        {
            ResolveEventHandler h = (s, e) => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.FullName == e.Name);
            AppDomain.CurrentDomain.AssemblyResolve += h;
            try { Assembly a = Assembly.Load(bytes); a.GetTypes(); return a; }
            finally { AppDomain.CurrentDomain.AssemblyResolve -= h; }
        }

        [Fact]
        public void The_unrewritten_fixture_really_breaks_like_an_old_mod()
        {
            string dll = BuildFixtureMod("FixtureModRaw");
            Assert.ThrowsAny<Exception>(() => LoadRewritten(File.ReadAllBytes(dll)));   // TypeLoadException: MyModel lacks Hit
        }

        [Fact]
        public void A_removed_call_is_redirected_to_its_shim()
        {
            string dll = BuildFixtureMod("FixtureModCall");
            Assembly a = LoadRewritten(Rewrite(dll, Target(dll, RewriteCache.Sha256(dll))));
            int r = (int)a.GetType("Mod.User").GetMethod("Use").Invoke(null, new object[] { 3 });
            Assert.Equal(307, r);   // Shims.OldCall(3) -> Api.NewCall(3, 7)
        }

        [Fact]
        public void A_missing_abstract_member_is_added_and_forwards_to_the_model_under_it()
        {
            string dll = BuildFixtureMod("FixtureModForward");
            Assembly a = LoadRewritten(Rewrite(dll, Target(dll, RewriteCache.Sha256(dll))));
            var model = (CweFakeGame.SimModel)Activator.CreateInstance(a.GetType("Mod.MyModel"));
            model.Initialize(new CweFakeGame.DefaultSimModel());
            Assert.Equal(40, model.Hit(4, 1f));        // added: BaseModel.Hit
            Assert.Equal("mod", model.Name());          // the mod's own stays
            int x = 5; model.Touch(ref x); Assert.Equal(6, x);   // by-ref passes through
            Assert.Equal(2.5, model.Weight());

            var alone = (CweFakeGame.SimModel)Activator.CreateInstance(a.GetType("Mod.MyModel"));
            Assert.Equal(0, alone.Hit(4, 1f));          // no model under it: default, no crash
            Assert.Equal(0.0, alone.Weight());
        }

        [Fact]
        public void An_unchanged_hash_reuses_the_rewrite_without_making_it_again()
        {
            string dll = BuildFixtureMod("FixtureModCache");
            var allow = new[] { Target(dll, RewriteCache.Sha256(dll)) };
            int made = 0;
            Func<RewriteTarget, byte[]> rw = t => { made++; return Rewrite(dll, t); };

            RewriteCache.Decision first = RewriteCache.Resolve(dll, allow, rw);
            Assert.True(first.Rewrote);
            Assert.Equal(RewriteCache.SiblingOf(dll), first.Load);
            Assert.True(File.Exists(first.Load));

            RewriteCache.Decision second = RewriteCache.Resolve(dll, allow, rw);
            Assert.False(second.Rewrote);
            Assert.Equal(first.Load, second.Load);
            Assert.Contains("cached", second.Log);
            Assert.Equal(1, made);
        }

        [Fact]
        public void A_changed_original_stands_the_rewriter_down_and_deletes_the_stale_sibling()
        {
            string dll = BuildFixtureMod("FixtureModStale");
            byte[] before = File.ReadAllBytes(dll);
            var allow = new[] { Target(dll, RewriteCache.Sha256(dll)) };
            RewriteCache.Resolve(dll, allow, t => Rewrite(dll, t));
            Assert.True(File.Exists(RewriteCache.SiblingOf(dll)));

            File.AppendAllText(dll, "x");   // the author's update: another hash
            RewriteCache.Decision d = RewriteCache.Resolve(dll, allow, t => throw new Exception("must not rewrite"));
            Assert.Equal(dll, d.Load);
            Assert.Contains("stands down", d.Log);
            Assert.False(File.Exists(RewriteCache.SiblingOf(dll)));
            Assert.False(File.Exists(RewriteCache.StampOf(dll)));
            Assert.Equal(before.Length + 1, new FileInfo(dll).Length);   // the original is only ever read
        }

        [Fact]
        public void A_dll_not_on_the_list_is_not_even_hashed()
        {
            string dll = BuildFixtureMod("FixtureModOther", "SomeoneElse.dll");
            RewriteCache.Decision d = RewriteCache.Resolve(dll, new[] { Target(Path.Combine(_dir, "Listed.dll"), new string('0', 64)) }, t => throw new Exception("no"));
            Assert.Equal(dll, d.Load);
            Assert.Null(d.Log);
        }

        [Fact]
        public void A_failed_rewrite_loads_the_original_and_logs_one_line()
        {
            string dll = BuildFixtureMod("FixtureModFail");
            string hash = RewriteCache.Sha256(dll);
            var wrong = Target(dll, hash, redirect: false, forward: false);
            wrong.Redirects.Add(new CallRedirect { From = "System.Void CweFakeGame.Api::NotCalled()", ShimType = "CweFakeGame.Shims", ShimMethod = "OldCall" });
            RewriteCache.Decision d = RewriteCache.Resolve(dll, new[] { wrong }, t => Rewrite(dll, t));
            Assert.Equal(dll, d.Load);
            Assert.Contains("rewrite failed", d.Log);
            Assert.DoesNotContain("\n", d.Log);
            Assert.False(File.Exists(RewriteCache.SiblingOf(dll)));
            Assert.Equal(hash, RewriteCache.Sha256(dll));
        }

        [Fact]
        public void A_rule_change_makes_the_rewrite_again()
        {
            string dll = BuildFixtureMod("FixtureModRules");
            string hash = RewriteCache.Sha256(dll);
            RewriteCache.Resolve(dll, new[] { Target(dll, hash, redirect: true, forward: true) }, t => Rewrite(dll, t));
            int made = 0;
            RewriteCache.Decision d = RewriteCache.Resolve(dll, new[] { Target(dll, hash, redirect: false, forward: true) }, t => { made++; return Rewrite(dll, t); });
            Assert.True(d.Rewrote);
            Assert.Equal(1, made);
        }

        [Fact]
        public void The_allowlist_pins_each_dll_to_one_hash()
        {
            Assert.NotEmpty(Allowlist.Targets);
            foreach (RewriteTarget t in Allowlist.Targets)
            {
                Assert.Matches("^[0-9a-f]{64}$", t.Sha256);
                Assert.EndsWith(".dll", t.DllName);
                Assert.True(t.Redirects.Count + t.Forwards.Count > 0, t.Module);
                Assert.All(t.Redirects, r => Assert.Equal(Allowlist.Shims, r.ShimType));
            }
            Assert.Equal(Allowlist.Targets.Count, Allowlist.Targets.Select(t => t.DllName.ToLowerInvariant()).Distinct().Count());
        }
    }
}
