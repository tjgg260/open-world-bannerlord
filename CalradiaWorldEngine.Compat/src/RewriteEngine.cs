using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace CalradiaWorldEngine.Compat
{
    /// <summary>Rewrites one allowlisted mod DLL in memory (Mono.Cecil): calls to removed game members go to static shims,
    /// and classes missing new abstract members get forwarding overrides. The input file is only read. Game-free: the
    /// offline tests drive it with fixture assemblies.</summary>
    public static class RewriteEngine
    {
        /// <summary>Bump when the engine's output changes, so cached rewrites are made again.</summary>
        public const string EngineVersion = "cwe157-engine-1";

        public sealed class Report
        {
            public int Redirected;
            public int MembersAdded;
            public readonly List<string> Notes = new List<string>();
            public override string ToString() => $"{Redirected} call(s) redirected, {MembersAdded} member(s) added" + (Notes.Count > 0 ? " (" + string.Join("; ", Notes) + ")" : "");
        }

        /// <param name="source">the mod's original DLL</param>
        /// <param name="shimAssembly">the DLL holding the shim classes named by the redirects</param>
        /// <param name="searchDirs">where the game's and the mod's references are found</param>
        public static byte[] Rewrite(string source, RewriteTarget target, string shimAssembly, IEnumerable<string> searchDirs, out Report report)
        {
            report = new Report();
            using (var resolver = new DefaultAssemblyResolver())
            {
                foreach (string d in searchDirs.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)) resolver.AddSearchDirectory(d);
                resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(source)));
                var rp = new ReaderParameters { AssemblyResolver = resolver, InMemory = true, ReadSymbols = false };
                using (ModuleDefinition module = ModuleDefinition.ReadModule(source, rp))
                using (ModuleDefinition shims = ModuleDefinition.ReadModule(shimAssembly, new ReaderParameters { AssemblyResolver = resolver, InMemory = true }))
                {
                    Redirect(module, shims, target, report);
                    foreach (AbstractForward f in target.Forwards) Forward(module, f, report);
                    if (report.Redirected == 0 && report.MembersAdded == 0) throw new InvalidOperationException("no rule matched: the DLL is not the one the rules were written for");
                    module.Attributes &= ~ModuleAttributes.StrongNameSigned;   // a changed assembly can't keep a signature
                    using (var ms = new MemoryStream()) { module.Write(ms); return ms.ToArray(); }
                }
            }
        }

        private static void Redirect(ModuleDefinition module, ModuleDefinition shims, RewriteTarget target, Report report)
        {
            if (target.Redirects.Count == 0) return;
            var to = new Dictionary<string, MethodReference>(StringComparer.Ordinal);
            var hits = target.Redirects.ToDictionary(r => r.From, r => 0, StringComparer.Ordinal);
            foreach (CallRedirect r in target.Redirects)
            {
                TypeDefinition st = shims.GetType(r.ShimType) ?? throw new InvalidOperationException("no shim type " + r.ShimType);
                MethodDefinition[] ms = st.Methods.Where(m => m.Name == r.ShimMethod && m.IsStatic).ToArray();
                if (ms.Length != 1) throw new InvalidOperationException($"shim {r.ShimType}.{r.ShimMethod}: {ms.Length} static methods of that name");
                to[r.From] = module.ImportReference(ms[0]);
            }
            foreach (TypeDefinition t in module.GetTypes())
                foreach (MethodDefinition m in t.Methods.Where(m => m.HasBody))
                    foreach (Instruction i in m.Body.Instructions)
                    {
                        if (!(i.Operand is MethodReference mr) || mr is MethodDefinition) continue;
                        string key = mr.GetElementMethod().FullName;
                        if (!to.TryGetValue(key, out MethodReference shim)) continue;
                        if (mr is GenericInstanceMethod) throw new InvalidOperationException("generic call to " + key + ": not supported");
                        if (i.OpCode != OpCodes.Call && i.OpCode != OpCodes.Callvirt && i.OpCode != OpCodes.Newobj)
                            throw new InvalidOperationException($"{i.OpCode} of {key} in {t.FullName}.{m.Name}: only calls are redirected");
                        // a constrained. prefix belongs to the old callvirt; the shim is a static call
                        if (i.Previous != null && i.Previous.OpCode == OpCodes.Constrained) { i.Previous.OpCode = OpCodes.Nop; i.Previous.Operand = null; }
                        i.OpCode = OpCodes.Call;
                        i.Operand = shim;
                        hits[key]++; report.Redirected++;
                    }
            // the file is pinned by hash, so a rule that finds nothing is a wrong rule: fail, and the original loads
            foreach (KeyValuePair<string, int> h in hits.Where(h => h.Value == 0)) throw new InvalidOperationException("no call to " + h.Key);
        }

        private static void Forward(ModuleDefinition module, AbstractForward f, Report report)
        {
            int before = report.MembersAdded;
            foreach (TypeDefinition t in module.GetTypes().Where(x => x.IsClass && x.BaseType != null).ToList())
            {
                if (t.BaseType.FullName != f.RootType) continue;
                TypeDefinition root = t.BaseType.Resolve() ?? throw new InvalidOperationException("can't resolve " + f.RootType);
                MethodReference baseModel = BaseModelGetter(module, root);
                foreach (MethodDefinition am in root.Methods.Where(m => m.IsAbstract).ToList())
                {
                    if (t.Methods.Any(m => !m.IsStatic && m.Name == am.Name && SameSignature(m, am))) continue;
                    t.Methods.Add(MakeForward(module, am, baseModel));
                    report.MembersAdded++;
                    report.Notes.Add(t.Name + "." + am.Name);
                }
            }
            if (report.MembersAdded == before) throw new InvalidOperationException("no class lacks a member of " + f.RootType);
        }

        /// <summary>Same name is checked by the caller; return and parameter types compared by full name (the mod's
        /// references and the game's definitions are different objects).</summary>
        private static bool SameSignature(MethodDefinition a, MethodDefinition b)
        {
            if (a.ReturnType.FullName != b.ReturnType.FullName || a.Parameters.Count != b.Parameters.Count || a.GenericParameters.Count != b.GenericParameters.Count) return false;
            for (int k = 0; k < a.Parameters.Count; k++) if (a.Parameters[k].ParameterType.FullName != b.Parameters[k].ParameterType.FullName) return false;
            return true;
        }

        /// <summary>The <c>BaseModel</c> getter on the root's generic base (MBGameModel&lt;Root&gt;), as a reference on the
        /// closed generic type, or null when the chain has none.</summary>
        private static MethodReference BaseModelGetter(ModuleDefinition module, TypeDefinition root)
        {
            for (TypeReference b = root.BaseType; b != null; )
            {
                TypeDefinition bd = b.Resolve();
                if (bd == null) return null;
                MethodDefinition g = bd.Methods.FirstOrDefault(m => m.Name == "get_BaseModel" && !m.IsStatic && m.Parameters.Count == 0);
                if (g != null)
                {
                    // the open getter's return type stays the class's own !0; the parent is the closed MBGameModel`1<Root>
                    MethodReference open = module.ImportReference(g);
                    return new MethodReference(open.Name, open.ReturnType, module.ImportReference(b)) { HasThis = true };
                }
                b = bd.BaseType;
            }
            return null;
        }

        private static MethodDefinition MakeForward(ModuleDefinition module, MethodDefinition am, MethodReference baseModel)
        {
            if (am.HasGenericParameters) throw new InvalidOperationException("generic abstract " + am.FullName + ": not supported");
            var attrs = (am.Attributes & MethodAttributes.MemberAccessMask) | MethodAttributes.Virtual | MethodAttributes.HideBySig;
            var md = new MethodDefinition(am.Name, attrs, module.ImportReference(am.ReturnType));
            foreach (ParameterDefinition p in am.Parameters) md.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, module.ImportReference(p.ParameterType)));
            ILProcessor il = md.Body.GetILProcessor();
            bool isVoid = am.ReturnType.FullName == "System.Void";
            Instruction call = il.Create(OpCodes.Nop);
            if (baseModel != null)
            {
                // var b = this.BaseModel; if (b != null) return b.X(args);
                il.Append(il.Create(OpCodes.Ldarg_0));
                il.Append(il.Create(OpCodes.Call, baseModel));
                il.Append(il.Create(OpCodes.Dup));
                il.Append(il.Create(OpCodes.Brtrue, call));
                il.Append(il.Create(OpCodes.Pop));
            }
            // no model under it: the default value (and out parameters left as the caller passed them)
            if (!isVoid)
            {
                var v = new VariableDefinition(md.ReturnType);
                md.Body.Variables.Add(v); md.Body.InitLocals = true;
                il.Append(il.Create(OpCodes.Ldloca, v));
                il.Append(il.Create(OpCodes.Initobj, md.ReturnType));
                il.Append(il.Create(OpCodes.Ldloc, v));
            }
            il.Append(il.Create(OpCodes.Ret));
            if (baseModel != null)
            {
                il.Append(call);
                for (int k = 0; k < md.Parameters.Count; k++) il.Append(il.Create(OpCodes.Ldarg, md.Parameters[k]));
                il.Append(il.Create(OpCodes.Callvirt, module.ImportReference(am)));
                il.Append(il.Create(OpCodes.Ret));
            }
            return md;
        }
    }
}
