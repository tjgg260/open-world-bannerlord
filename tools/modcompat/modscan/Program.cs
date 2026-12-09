// Reads a mod DLL's metadata with Cecil only. Never loads or runs the DLL.
// ModScan.exe <list.txt: one dll path per line> <out.tsv>
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Text;
using Mono.Cecil; using Mono.Cecil.Cil;
static class P {
  static string G = @"C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord";
  static TextWriter O;
  static void R(params string[] f) { O.WriteLine(string.Join("\t", f.Select(s => (s ?? "").Replace("\t"," ").Replace("\n"," ").Replace("\r","")))); }
  static string[] X = (Environment.GetEnvironmentVariable("MODSCAN_EXTRA") ?? "").Split(new[]{','}, StringSplitOptions.RemoveEmptyEntries);
  static bool Game(string s) => s != null && (X.Any(x => s == x) || s.StartsWith("TaleWorlds.") || s.StartsWith("SandBox") || s.StartsWith("StoryMode") || s.StartsWith("NavalDLC"));
  static string Scope(TypeReference t) { while (t is TypeSpecification s) t = s.ElementType; while (t.DeclaringType != null) t = t.DeclaringType; return (t.Scope as AssemblyNameReference)?.Name; }
  static int Main(string[] a) {
    O = new StreamWriter(a[1], false, new UTF8Encoding(false));
    var dirs = new List<string> { Path.Combine(G, "bin", "Win64_Shipping_Client") };
    foreach (var m in new[] { "Native", "SandBox", "SandBoxCore", "StoryMode", "CustomBattle", "NavalDLC", "BirthAndDeath", "Multiplayer", "Bannerlord.Harmony", "Bannerlord.ButterLib", "Bannerlord.UIExtenderEx", "Bannerlord.MBOptionScreen" })
      dirs.Add(Path.Combine(G, "Modules", m, "bin", "Win64_Shipping_Client"));
    foreach (var d in (Environment.GetEnvironmentVariable("MODSCAN_DIRS") ?? "").Split(new[]{'|'}, StringSplitOptions.RemoveEmptyEntries)) dirs.Add(d);
    foreach (var dll in File.ReadAllLines(a[0]).Where(l => l.Trim() != "")) {
      R("DLL", dll);
      try { Scan(dll, dirs); } catch (Exception e) { R("ERROR", e.GetType().Name + ": " + e.Message); }
      O.Flush();
    }
    O.Close(); return 0;
  }
  static void Scan(string dll, List<string> dirs) {
    var res = new DefaultAssemblyResolver();
    foreach (var d in dirs.Where(Directory.Exists)) res.AddSearchDirectory(d);
    res.AddSearchDirectory(Path.GetDirectoryName(dll));
    var mod = ModuleDefinition.ReadModule(dll, new ReaderParameters { AssemblyResolver = res });
    R("ASM", mod.Assembly.Name.Name, mod.Assembly.Name.Version.ToString());
    R("REFS", string.Join(" ", mod.AssemblyReferences.Select(x => x.Name + "=" + x.Version)));
    foreach (var ca in mod.Assembly.CustomAttributes.Where(c => c.AttributeType.Name.Contains("TargetFramework")))
      R("TFM", ca.ConstructorArguments.Count > 0 ? ca.ConstructorArguments[0].Value?.ToString() : "");
    bool gameRefs = mod.AssemblyReferences.Any(x => Game(x.Name));
    // Obfuscation hint: many types with non-identifier names
    int odd = mod.GetTypes().Count(t => t.Name.Any(ch => ch > 0x7f) || t.Name.Length == 0);
    R("TYPES", mod.GetTypes().Count().ToString(), odd.ToString());
    var miss = new Dictionary<string, HashSet<string>>(); int checkedRefs = 0;
    var gameTypes = new HashSet<string>(); var members = new HashSet<string>();
    void Check(object op, string holder) {
      string m = null;
      try {
        switch (op) {
          case MethodReference mr when !(mr is MethodDefinition):
            if (!Game(Scope(mr.DeclaringType))) return; checkedRefs++; gameTypes.Add(mr.DeclaringType.GetElementType().FullName); members.Add(mr.DeclaringType.GetElementType().Name + "::" + mr.Name);
            if (mr.Resolve() == null) m = "method " + mr.GetElementMethod().FullName; break;
          case FieldReference fr when !(fr is FieldDefinition):
            if (!Game(Scope(fr.DeclaringType))) return; checkedRefs++; gameTypes.Add(fr.DeclaringType.GetElementType().FullName);
            if (fr.Resolve() == null) m = "field " + fr.FullName; break;
          case TypeReference tr when !(tr is TypeDefinition):
            if (tr is GenericParameter || !Game(Scope(tr))) return; checkedRefs++; gameTypes.Add(tr.GetElementType().FullName);
            if (tr.Resolve() == null) m = "type " + tr.FullName; break;
        }
      } catch (AssemblyResolutionException e) { m = "assembly " + e.AssemblyReference.Name; }
      catch (Exception e) { m = "err " + e.GetType().Name; }
      if (m == null) return;
      if (!miss.TryGetValue(m, out var s)) miss[m] = s = new HashSet<string>(); s.Add(holder);
    }
    foreach (var t in mod.GetTypes()) { try {
      if (t.BaseType != null) {
        Check(t.BaseType, t.FullName + " (base)");
        try { if (Game(Scope(t.BaseType))) R("BASE", t.FullName, t.BaseType.FullName); } catch { }
      }
      foreach (var i in t.Interfaces) Check(i.InterfaceType, t.FullName + " (iface)");
      foreach (var f in t.Fields) Check(f.FieldType, t.FullName + "." + f.Name);
      // static Harmony attributes
      var clsTargets = Attr(t.CustomAttributes);
      foreach (var m in t.Methods) {
        var mt = Attr(m.CustomAttributes);
        if (mt.Count > 0 || clsTargets.Count > 0 && (m.Name == "Prefix" || m.Name == "Postfix" || m.Name == "Transpiler" || m.Name == "Finalizer" || m.CustomAttributes.Any(c => c.AttributeType.Name.StartsWith("Harmony")))) {
          string tp = clsTargets.Concat(mt).FirstOrDefault(x => x.StartsWith("T:"));
          string nm = clsTargets.Concat(mt).FirstOrDefault(x => x.StartsWith("M:"));
          string kind = m.CustomAttributes.Select(c => c.AttributeType.Name).FirstOrDefault(n => n.StartsWith("HarmonyPrefix") || n.StartsWith("HarmonyPostfix") || n.StartsWith("HarmonyTranspiler") || n.StartsWith("HarmonyFinalizer")) ?? m.Name;
          if (tp != null || nm != null) R("HPATCH", (tp ?? "T:?").Substring(2) + "." + (nm ?? "M:?").Substring(2), kind, t.FullName, m.ReturnType.FullName);
        }
        Check(m.ReturnType, t.FullName + "." + m.Name);
        foreach (var p in m.Parameters) Check(p.ParameterType, t.FullName + "." + m.Name);
        if (!m.HasBody) continue;
        foreach (var v in m.Body.Variables) Check(v.VariableType, t.FullName + "." + m.Name);
        var ins = m.Body.Instructions;
        for (int k = 0; k < ins.Count; k++) {
          var i = ins[k];
          if (i.Operand is MemberReference) Check(i.Operand, t.FullName + "." + m.Name);
          if (i.Operand is MethodReference r) {
            string dt = r.DeclaringType.FullName;
            if ((dt == "HarmonyLib.AccessTools" && (r.Name == "Method" || r.Name == "DeclaredMethod" || r.Name.StartsWith("Property"))) || (dt == "System.Type" && r.Name == "GetMethod")) {
              string tok = null, str = null;
              for (int b = k - 1; b >= 0 && b >= k - 12; b--) {
                if (str == null && ins[b].OpCode == OpCodes.Ldstr) str = (string)ins[b].Operand;
                if (tok == null && ins[b].OpCode == OpCodes.Ldtoken && ins[b].Operand is TypeReference tt) tok = tt.FullName;
              }
              R("ATOOLS", (tok ?? "?") + "." + (str ?? "?"), r.Name, t.FullName + "." + m.Name);
            }
            if (dt == "HarmonyLib.AccessTools" && r.Name == "TypeByName") {
              for (int b = k - 1; b >= 0 && b >= k - 3; b--) if (ins[b].OpCode == OpCodes.Ldstr) { R("TYPEBYNAME", (string)ins[b].Operand); break; }
            }
            if (dt == "HarmonyLib.Harmony" && (r.Name == "Patch" || r.Name == "PatchAll" || r.Name == "PatchCategory")) R("MANUAL", r.Name, t.FullName + "." + m.Name);
          }
        }
      }
    } catch (Exception e) { R("TERR", t.FullName, e.GetType().Name); } }
    // Unimplemented abstract members: a concrete class over a game base (or game interface) that lacks a member the installed
    // game declares abstract. The CLR refuses to load such a type (TypeLoadException) when a method that names it is compiled.
    foreach (var t in mod.GetTypes()) { try {
      if (t.IsAbstract || t.IsInterface || t.BaseType == null) continue;
      var chain = new List<TypeDefinition>(); TypeReference b = t.BaseType; bool gameBase = false;
      while (b != null) { TypeDefinition bd; try { bd = b.Resolve(); } catch { bd = null; } if (bd == null) break; if (Game(Scope(b))) gameBase = true; chain.Add(bd); b = bd.BaseType; }
      if (Environment.GetEnvironmentVariable("MODSCAN_DEBUG") == t.Name) { R("DBG", t.FullName, gameBase.ToString(), string.Join(">", chain.Select(c => c.FullName + "@" + c.Module.Assembly.Name.Name))); foreach (var m in t.Methods) R("DBGM", m.Name, m.IsVirtual.ToString(), m.IsNewSlot.ToString(), m.Overrides.Count.ToString()); foreach (var m in chain[0].Methods) R("DBGB", m.Name, m.IsAbstract.ToString(), m.IsVirtual.ToString(), string.Join(",", m.Parameters.Select(x => x.ParameterType.FullName))); }
      if (!gameBase || chain.Count == 0) continue;
      string Sig(MethodReference m) => m.Name + "(" + string.Join(",", m.Parameters.Select(x => x.ParameterType.FullName)) + ")";
      var impl = new HashSet<string>();
      foreach (var m in t.Methods) if (m.IsVirtual && !m.IsAbstract) { impl.Add(Sig(m)); foreach (var o in m.Overrides) impl.Add(Sig(o)); }
      foreach (var bd in chain) {
        foreach (var m in bd.Methods) {
          if (m.IsAbstract && !impl.Contains(Sig(m))) {
            bool isGame = Game(bd.Module.Assembly.Name.Name);
            if (isGame) R("ABSTRACT", t.FullName, bd.FullName + "::" + Sig(m));
          }
          if (m.IsVirtual && !m.IsAbstract) impl.Add(Sig(m));
        }
      }
      // Game models (1.5.x stacks them: AddModel sets BaseModel to the previous one). Per overriding method: does it call down
      // the stack (BaseModel.<same>), into native's class it derives from (base.<same>), or neither (it replaces everything below)?
      var root = chain.FirstOrDefault(c => c.BaseType != null && (c.BaseType.Name == "MBGameModel`1" || c.BaseType.Name == "GameModel") && Game(c.Module.Assembly.Name.Name));
      if (root != null) {
        var dflt = chain.FirstOrDefault(c => !c.IsAbstract && Game(c.Module.Assembly.Name.Name));
        foreach (var m in t.Methods) {
          if (!m.IsVirtual || m.IsAbstract || !m.HasBody || m.Name.StartsWith("get_BaseModel")) continue;
          if (!chain.Any(bd => bd.Methods.Any(x => x.IsVirtual && Sig(x) == Sig(m)))) continue;
          bool viaBase = false, viaStack = false, readsStack = false;
          foreach (var i in m.Body.Instructions) {
            if (!(i.Operand is MethodReference r)) continue;
            if (r.Name == "get_BaseModel") readsStack = true;
            if (r.Name == m.Name && i.OpCode == OpCodes.Call && Game(Scope(r.DeclaringType))) viaBase = true;
            if (r.Name == m.Name && i.OpCode == OpCodes.Callvirt && Game(Scope(r.DeclaringType))) viaStack = true;  // BaseModel.X or a stored previous model (_baseModel.X)
          }
          R("MODELM", t.FullName, root.FullName, dflt?.FullName ?? "-", m.Name, viaStack ? "stack" : viaBase ? "base" : "replace");
        }
      }
      // overrides of members the game no longer has (dead code: native never calls them)
      foreach (var m in t.Methods) {
        if (!m.IsVirtual || m.IsNewSlot || m.IsAbstract || m.Overrides.Count > 0) continue;
        bool found = chain.Any(bd => bd.Methods.Any(x => x.IsVirtual && Sig(x) == Sig(m))) || new[] { "ToString", "Equals", "GetHashCode", "Finalize" }.Contains(m.Name);
        if (!found) R("ORPHANOVR", t.FullName, Sig(m));
      }
    } catch (Exception e) { R("AERR", t.FullName, e.GetType().Name); } }
    R("REFCOUNT", checkedRefs.ToString(), miss.Count.ToString());
    foreach (var kv in miss.OrderBy(k => k.Key)) R("MISSREF", kv.Key, string.Join(" | ", kv.Value.OrderBy(s => s).Take(4)), kv.Value.Count.ToString());
    R("GAMETYPES", string.Join(" ", gameTypes.OrderBy(x => x))); R("MEMBERS", string.Join(" ", members.OrderBy(x => x)));
  }
  static List<string> Attr(IEnumerable<CustomAttribute> cas) {
    var l = new List<string>();
    foreach (var c in cas) {
      if (!c.AttributeType.Name.StartsWith("HarmonyPatch")) continue;
      try {
        foreach (var arg in c.ConstructorArguments) {
          if (arg.Value is TypeReference tr) l.Add("T:" + tr.FullName);
          else if (arg.Value is string s) l.Add("M:" + s);
        }
      } catch { }
    }
    return l;
  }
}
