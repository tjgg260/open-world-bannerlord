using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Per-tile ground textures (tools/re/TERRAIN_PER_PLACE.md sections 5 and 12): each terrain node draws its own textures in the
    /// world's textured slots, compiled once by the engine like any other shader variant.
    /// The extra textures are real engine materials: 0x144df0 reads every module's ModuleData/terrain_materials.xml into the map at
    /// 0xd9e1a8, one material per texture and season (name: base_season, 0 summer, 1 fall, 2 winter, 3 spring).
    /// Before the generator files its weight maps (0x451039) each extra gets a terrain layer object as 0x428606 makes them, and goes
    /// through 0x454630 with a layer number from 16 up, on a stub of the terrain that holds those objects: the textures join the
    /// lists, and the generator's map (gen+0x30) has their (list, slice) once the lists are final. When its text is done (0x45134e)
    /// each palette gets a copy of the text with its slots' cases rewritten and a descriptor block (0x2178a0, on the season's
    /// materials). Every later reader goes through the node: 0x418840 (all nodes after the generator, and the ring's commit) takes its
    /// text at 0x41889d, where a cave gives the node its palette's text and block, and 0x441aa0 ends in a cave adding the palette id to the
    /// key's bits 19 up. So a season change and the ring's commit keep the palettes. The calls of 0x42d270 only check it took.
    /// Off unless terrain_palettes.txt (a test) or terrain_palettes_<world>.txt (the builder's, kept with its world) is in the module folder. Lines: "world nodes_x nodes_y node_size";
    /// "extra material_base", numbered from 0; "palette id" + 16 words (- the world's own slot, s3 world slot 3, e12 extra 12);
    /// "node x y id"; "fill format px material_base": a real texture that pads a list (PadLists).
    /// </summary>
    internal static class TerrainPalettes
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void OneArg(IntPtr a);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void LayerSetup(IntPtr layer, IntPtr material, int index);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Register(IntPtr generator, int layer, int typeIndex);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Describe(IntPtr material, IntPtr descriptor, IntPtr context);

        private const int ExtrasSite = 0x451039, FilerTarget = 0x4548b0, BuiltSite = 0x45134e, BuiltTarget = 0x451d40, TextSite = 0x41889d, KeySite = 0x441bd4;
        private static readonly byte[] TextBytes = { 0x49, 0x8B, 0x80, 0xF0, 0x1D, 0x00, 0x00 };                                     // mov rax, [r8 + 0x1df0]
        private static readonly byte[] KeyBytes = { 0xC1, 0xE2, 0x11, 0x0B, 0xD0, 0x89, 0x91, 0x40, 0x06, 0x00, 0x00, 0xC3 };        // shl edx, 17; or edx, eax; mov [rcx + 0x640], edx; ret
        private static readonly int[] TextSites = { 0x1ccb25, 0x4c3515 };
        private const int TextTarget = 0x42d270;
        private const int Materials = 0xd9e1a8, LayerVtable = 0xae8238, LayerInit = 0x62b10, RegisterFn = 0x454630, DescribeFn = 0x2178a0;
        private const int GeneratorAt = 0x1c68, GenTerrain = 0x190, GenLayerMap = 0x30;
        private const int FirstExtraLayer = 16, LowQualityByte = 0x1e58, LayerObjectSize = 0x158, DescriptorSize = 0x1a0, TerrainDescriptors = 0x1f0, TerrainContext = 0x188;
        private const int PaletteShift = 19, Bc5 = 0x15, Dxt5 = 0x13;
        private static readonly Dictionary<string, int> FormatCode = new Dictionary<string, int> { { "DXT1", 15 }, { "BC4", 20 }, { "BC5", 21 }, { "BC7", 23 } };

        // The generator's texture types by function, as the table at 0xa7bbe0 keys them.
        private static readonly Dictionary<string, int> TypeOf = new Dictionary<string, int>
        {
            { "diffuse", 0 }, { "areamap", 1 }, { "detail_normal", 2 }, { "specularmap", 3 }, { "splattingmap", 4 }, { "displacement", 6 },
        };
        private static readonly Regex ListName = new Regex(@"Texture2DArray (texturelist(\d+)_(\d+)_(\d+)_\w+?_\d+) : register");
        private static readonly Regex SampleCase = new Regex(@"value = (texturelist\d+_\w+)\.SampleGrad\((\w+), float3\(tex_coord, (\d+)\)");

        private sealed class Plan
        {
            public int NodesX, NodesY;
            public float NodeSize;
            public readonly List<string> Extras = new List<string>();
            public readonly List<(string format, int px, string name)> Fills = new List<(string, int, string)>();
            public readonly Dictionary<int, string[]> Palettes = new Dictionary<int, string[]>();
            public readonly List<(int x, int y, int palette)> Nodes = new List<(int, int, int)>();
        }

        private static Plan _plan;
        private static IntPtr _image;
        private static OneArg _onGenerator, _onBuilt, _onTerrain;   // the caves call them for the life of the process
        private static IntPtr _data, _texts, _blocks, _ids;           // the caves' data: terrain, the node tables, the nodes a row
        private static readonly Dictionary<string, IntPtr> TextCache = new Dictionary<string, IntPtr>();
        private static readonly Dictionary<int, IntPtr> Blocks = new Dictionary<int, IntPtr>();
        private static LayerSetup _layerSetup;
        private static OneArg _layerInit;
        private static Register _register;
        private static Describe _describe;
        private static readonly Dictionary<IntPtr, IntPtr> LayerOfMaterial = new Dictionary<IntPtr, IntPtr>();
        private static IntPtr[] _extraMaterials, _extraLayers;

        public static void Apply()
        {
            try
            {
                // The loaded world's own palettes (WorldFiles: the first file of a module with several worlds was another world's).
                string path = WorldFiles.Pick("terrain_palettes", ".txt", out string picked);
                if (path == null || !BattleSettings.EnginePatches) return;
                Log.Info($"terrain palettes: {Path.GetFileName(path)} -- {picked}");
                if (File.Exists(Path.Combine(ModulePaths.Own, "terrain_palette_test.txt")))
                {
                    Log.Info("terrain palettes: not applied, terrain_palette_test.txt is on");
                    return;
                }
                _plan = Read(path);
                IntPtr image = EngineMap.Image;
                if (image == IntPtr.Zero) return;
                _image = image;
                string why = EngineMap.Status;
                if (!EngineMap.Known || !EngineMap.All(out why, ExtrasSite, FilerTarget, BuiltSite, BuiltTarget, TextSite, KeySite, TextTarget,
                                                       Materials, LayerVtable, LayerInit, RegisterFn, DescribeFn, TextSites[0], TextSites[1]))
                {
                    Log.Info("terrain palettes: not applied, " + why);
                    return;
                }
                // TerrainWeightLists may have put its cave at the filer's call: this one runs before whatever is called there.
                if (Marshal.ReadByte(EngineMap.At(ExtrasSite)) != 0xE8)
                {
                    Log.Info($"terrain palettes: not applied, unexpected bytes at 0x{ExtrasSite:x}");
                    return;
                }
                foreach (int rva in TextSites)
                {
                    if (Marshal.ReadByte(EngineMap.At(rva)) != 0xE8 || EngineMap.Rva(rva) + 5 + Marshal.ReadInt32(EngineMap.At(rva) + 1) != EngineMap.Rva(TextTarget))
                    {
                        Log.Info($"terrain palettes: not applied, unexpected bytes at 0x{rva:x}");
                        return;
                    }
                }
                if (Marshal.ReadByte(EngineMap.At(BuiltSite)) != 0xE8 || EngineMap.Rva(BuiltSite) + 5 + Marshal.ReadInt32(EngineMap.At(BuiltSite) + 1) != EngineMap.Rva(BuiltTarget) ||
                    !Same(EngineMap.At(TextSite), TextBytes) || !Same(EngineMap.At(KeySite), KeyBytes))
                {
                    Log.Info("terrain palettes: not applied, unexpected bytes at the text or key sites");
                    return;
                }
                _layerInit = Marshal.GetDelegateForFunctionPointer<OneArg>(EngineMap.At(LayerInit));
                _register = Marshal.GetDelegateForFunctionPointer<Register>(EngineMap.At(RegisterFn));
                _describe = Marshal.GetDelegateForFunctionPointer<Describe>(EngineMap.At(DescribeFn));
                _layerSetup = Marshal.GetDelegateForFunctionPointer<LayerSetup>(Marshal.ReadIntPtr(EngineMap.At(LayerVtable) + 8));
                _onGenerator = OnGenerator;
                _onBuilt = OnBuilt;
                _onTerrain = OnTerrain;
                int tableSize = _plan.NodesX * _plan.NodesY;
                _texts = Zeroed(tableSize * 8);
                _blocks = Zeroed(tableSize * 8);
                _ids = Zeroed(tableSize * 4);
                long filer = (EngineMap.At(ExtrasSite) + 5).ToInt64() + Marshal.ReadInt32(EngineMap.At(ExtrasSite) + 1);
                IntPtr caveFiler = Cave(image, _onGenerator, filer);
                IntPtr caveText = Cave(image, _onTerrain, EngineMap.At(TextTarget).ToInt64());
                IntPtr caveBuilt = Cave(image, _onBuilt, EngineMap.At(BuiltTarget).ToInt64());
                IntPtr nodeCaves = OcclusionLeakPatch.AllocNear(image, 256);
                if (caveFiler == IntPtr.Zero || caveText == IntPtr.Zero || caveBuilt == IntPtr.Zero || nodeCaves == IntPtr.Zero)
                {
                    Log.Info("terrain palettes: no memory near the engine for the caves");
                    return;
                }
                _data = nodeCaves + 192;
                Marshal.WriteInt64(_data, 0);
                Marshal.WriteIntPtr(_data + 8, _texts);
                Marshal.WriteIntPtr(_data + 16, _blocks);
                Marshal.WriteIntPtr(_data + 24, _ids);
                Marshal.WriteInt32(_data + 32, _plan.NodesY);
                WriteNodeCaves(nodeCaves);
                Patch(EngineMap.At(TextSite), new byte[] { 0xE8, 0, 0, 0, 0, 0x90, 0x90 }, nodeCaves);
                Patch(EngineMap.At(KeySite), new byte[] { 0xE9, 0, 0, 0, 0, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 }, nodeCaves + 112);
                Call(EngineMap.At(BuiltSite), caveBuilt);
                Call(EngineMap.At(ExtrasSite), caveFiler);
                foreach (int rva in TextSites) Call(EngineMap.At(rva), caveText);
                Log.Info($"code patch: terrain palettes armed, {_plan.Extras.Count} extra textures, {_plan.Palettes.Count} palettes on {_plan.Nodes.Count} nodes" +
                         (filer == EngineMap.At(FilerTarget).ToInt64() ? "" : ", after the weight lists' cave"));
            }
            catch (Exception e)
            {
                Log.Info($"terrain palettes failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static Plan Read(string path)
        {
            var plan = new Plan();
            foreach (string line in File.ReadAllLines(path))
            {
                string[] p = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length == 0) continue;
                switch (p[0])
                {
                    case "world":
                        plan.NodesX = int.Parse(p[1]);
                        plan.NodesY = int.Parse(p[2]);
                        plan.NodeSize = float.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture);
                        break;
                    case "extra":
                        plan.Extras.Add(p[1]);
                        break;
                    case "fill":
                        plan.Fills.Add((p[1], int.Parse(p[2]), p[3]));
                        break;
                    case "palette":
                        if (p.Length != 18) throw new FormatException("a palette line has an id and 16 words: " + line);
                        plan.Palettes[int.Parse(p[1])] = p.Skip(2).ToArray();
                        break;
                    case "node":
                        plan.Nodes.Add((int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3])));
                        break;
                }
            }
            return plan;
        }

        /// <summary>push rcx; call the callback with the same rcx; pop rcx; jmp on.</summary>
        private static IntPtr Cave(IntPtr image, OneArg callback, long onward)
        {
            IntPtr cave = OcclusionLeakPatch.AllocNear(image, 64);
            if (cave == IntPtr.Zero) return IntPtr.Zero;
            const int pointerAt = 32;
            var code = new List<byte>();
            code.Add(0x51);                                              // push rcx
            code.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x20 });        // sub rsp, 0x20
            code.AddRange(new byte[] { 0xFF, 0x15 });                    // call [rip + to the pointer]
            code.AddRange(BitConverter.GetBytes(pointerAt - (code.Count + 4)));
            code.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x20 });        // add rsp, 0x20
            code.Add(0x59);                                              // pop rcx
            code.Add(0xE9);                                              // jmp onward
            code.AddRange(BitConverter.GetBytes((int)(onward - (cave.ToInt64() + code.Count + 4))));
            while (code.Count < pointerAt) code.Add(0xCC);
            code.AddRange(BitConverter.GetBytes(Marshal.GetFunctionPointerForDelegate(callback).ToInt64()));
            Marshal.Copy(code.ToArray(), 0, cave, code.Count);
            FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)code.Count);
            return cave;
        }

        private static bool Same(IntPtr at, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (Marshal.ReadByte(at + i) != bytes[i]) return false;
            }
            return true;
        }

        private static IntPtr Zeroed(int size)
        {
            IntPtr p = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i++) Marshal.WriteByte(p + i, 0);
            return p;
        }

        /// <summary>The two node caves; the data they read is at cave + 192: terrain at +0, the tables at +8, +16 and +24, the nodes a row at +32.
        /// At 0x41889d (a call; rbx = the node, r8 = its terrain, rcx is free there): the original load, then for our terrain the node's text in rax and its block.
        /// At 0x441bd4 (a jump; rcx = node + 0x80, edx the season, eax the usage; it ended the function): the key with the node's palette id. 0x441aa0 is a leaf, and its caller at 0x4270f2 keeps its node loop in r8 and r9 across it, so this cave keeps them.</summary>
        private static void WriteNodeCaves(IntPtr cave)
        {
            var code = new List<byte>();
            void Rip(byte[] op, int dataOffset)
            {
                code.AddRange(op);
                code.AddRange(BitConverter.GetBytes(192 + dataOffset - (code.Count + 4)));
            }
            code.AddRange(TextBytes);                                       // mov rax, [r8 + 0x1df0]
            Rip(new byte[] { 0x4C, 0x3B, 0x05 }, 0);                        // cmp r8, [terrain]
            int skip1 = code.Count + 1;
            code.AddRange(new byte[] { 0x75, 0 });                          // jne done
            code.Add(0x52);                                                 // push rdx
            code.AddRange(new byte[] { 0x8B, 0x53, 0x18 });                 // mov edx, [rbx + 0x18]    (x)
            Rip(new byte[] { 0x0F, 0xAF, 0x15 }, 32);                       // imul edx, [nodes a row]
            code.AddRange(new byte[] { 0x03, 0x53, 0x1C });                 // add edx, [rbx + 0x1c]    (y)
            Rip(new byte[] { 0x48, 0x8B, 0x0D }, 8);                        // mov rcx, [texts]
            code.AddRange(new byte[] { 0x48, 0x8B, 0x0C, 0xD1 });           // mov rcx, [rcx + rdx*8]
            code.AddRange(new byte[] { 0x48, 0x85, 0xC9 });                 // test rcx, rcx
            code.AddRange(new byte[] { 0x48, 0x0F, 0x45, 0xC1 });           // cmovne rax, rcx
            Rip(new byte[] { 0x48, 0x8B, 0x0D }, 16);                       // mov rcx, [blocks]
            code.AddRange(new byte[] { 0x48, 0x8B, 0x0C, 0xD1 });           // mov rcx, [rcx + rdx*8]
            code.AddRange(new byte[] { 0x48, 0x85, 0xC9 });                 // test rcx, rcx
            code.AddRange(new byte[] { 0x74, 0x07 });                       // je +7
            code.AddRange(new byte[] { 0x48, 0x89, 0x8B, 0xF0, 0x01, 0x00, 0x00 });   // mov [rbx + 0x1f0], rcx
            code.Add(0x5A);                                                 // pop rdx
            code[skip1] = (byte)(code.Count - (skip1 + 1));
            code.Add(0xC3);                                                 // done: ret
            if (code.Count > 112) throw new InvalidOperationException("text cave too long");
            while (code.Count < 112) code.Add(0xCC);
            code.AddRange(new byte[] { 0xC1, 0xE2, 0x11, 0x0B, 0xD0 });     // shl edx, 17; or edx, eax
            code.AddRange(new byte[] { 0x41, 0x50, 0x41, 0x51 });           // push r8; push r9
            code.AddRange(new byte[] { 0x4C, 0x8B, 0x41, 0x90 });           // mov r8, [rcx - 0x70]     (the terrain)
            Rip(new byte[] { 0x4C, 0x3B, 0x05 }, 0);                        // cmp r8, [terrain]
            int skip2 = code.Count + 1;
            code.AddRange(new byte[] { 0x75, 0 });                          // jne store
            code.AddRange(new byte[] { 0x44, 0x8B, 0x41, 0x98 });           // mov r8d, [rcx - 0x68]    (x)
            Rip(new byte[] { 0x44, 0x0F, 0xAF, 0x05 }, 32);                 // imul r8d, [nodes a row]
            code.AddRange(new byte[] { 0x44, 0x03, 0x41, 0x9C });           // add r8d, [rcx - 0x64]    (y)
            Rip(new byte[] { 0x4C, 0x8B, 0x0D }, 24);                       // mov r9, [ids]
            code.AddRange(new byte[] { 0x43, 0x0B, 0x14, 0x81 });           // or edx, [r9 + r8*4]
            code[skip2] = (byte)(code.Count - (skip2 + 1));
            code.AddRange(new byte[] { 0x41, 0x59, 0x41, 0x58 });           // store: pop r9; pop r8
            code.AddRange(new byte[] { 0x89, 0x91, 0x40, 0x06, 0x00, 0x00 });   // mov [rcx + 0x640], edx
            code.Add(0xC3);                                                 // ret
            if (code.Count > 192) throw new InvalidOperationException("key cave too long");
            Marshal.Copy(code.ToArray(), 0, cave, code.Count);
            FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)code.Count);
        }

        /// <summary>The bytes with a rel32 to target after their first byte.</summary>
        private static void Patch(IntPtr site, byte[] bytes, IntPtr target)
        {
            BitConverter.GetBytes((int)(target.ToInt64() - (site.ToInt64() + 5))).CopyTo(bytes, 1);
            VirtualProtect(site, (UIntPtr)bytes.Length, 0x40, out uint old);
            Marshal.Copy(bytes, 0, site, bytes.Length);
            VirtualProtect(site, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)bytes.Length);
        }

        private static void Call(IntPtr site, IntPtr target)
        {
            VirtualProtect(site + 1, (UIntPtr)4, 0x40, out uint old);
            Marshal.WriteInt32(site + 1, (int)(target.ToInt64() - (site.ToInt64() + 5)));
            VirtualProtect(site + 1, (UIntPtr)4, old, out _);
            FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)5);
        }

        private static bool IsOurWorld(IntPtr terrain) =>
            Marshal.ReadInt32(terrain + 0x14) == _plan.NodesX && Marshal.ReadInt32(terrain + 0x18) == _plan.NodesY &&
            Math.Abs(BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(terrain + 0x1c)), 0) - _plan.NodeSize) < 1f;

        private const int ByteSlot = (LowQualityByte - 0x80) / 8;     // the layer number whose slot in the stub would lie on the low-quality byte

        /// <summary>An extra's layer number on the stub.</summary>
        private static int LayerNumber(int extra) => FirstExtraLayer + extra + (FirstExtraLayer + extra >= ByteSlot ? 1 : 0);

        /// <summary>The generator, before it files the weight maps. rcx = generator. Runs on a load worker: direct memory and RVAs only.</summary>
        private static void OnGenerator(IntPtr generator)
        {
            try
            {
                IntPtr terrain = Marshal.ReadIntPtr(generator + GenTerrain);
                _extraMaterials = null;
                if (terrain == IntPtr.Zero || !IsOurWorld(terrain)) return;
                TerrainFloraMasks.OnWorld(terrain, _plan.NodesX, _plan.NodesY);
                Marshal.WriteInt64(_data, 0);     // back on when its palettes are built
                IntPtr scene = Marshal.ReadIntPtr(terrain + 0x68);
                int season = Marshal.ReadInt32(scene + 0x342c);
                var named = ReadMaterials();
                var materials = new IntPtr[_plan.Extras.Count];
                for (int i = 0; i < materials.Length; i++)
                {
                    string name = $"{_plan.Extras[i]}_{season}";
                    if (!named.TryGetValue(name, out materials[i]))
                    {
                        Log.Info($"terrain palettes: no material {name} among {named.Count} (is ModuleData/terrain_materials.xml in the module?); palettes off for this terrain");
                        return;
                    }
                }
                // The stub: only the scene, the low-quality byte and the layer objects are read by 0x454630. Its layer table runs over the byte, so LayerNumber skips that slot.
                int stubSize = Math.Max(0x2000, 0x80 + (LayerNumber(materials.Length + _plan.Fills.Count) + 1) * 8);
                IntPtr stub = Marshal.AllocHGlobal(stubSize);
                for (int i = 0; i < stubSize; i += 8) Marshal.WriteInt64(stub + i, 0);
                Marshal.WriteIntPtr(stub + 0x68, scene);
                // With the byte on, square 2048 textures file at 1024. Past 939 extras a layer pointer used to set it, so every whole-map reading to date has it on:
                // on for such a world until terrain_palette_2k.txt says otherwise (lists and video memory both move: tools/re/TERRAIN_PER_PLACE.md section 15).
                bool lowQuality = Marshal.ReadByte(terrain + LowQualityByte) != 0
                    || (materials.Length > 939 && !File.Exists(Path.Combine(ModulePaths.Own, "terrain_palette_2k.txt")));
                Marshal.WriteByte(stub + LowQualityByte, lowQuality ? (byte)1 : (byte)0);
                var layers = new IntPtr[materials.Length];
                for (int i = 0; i < materials.Length; i++)
                {
                    layers[i] = LayerOf(materials[i], LayerNumber(i));
                    Marshal.WriteIntPtr(stub + 0x80 + LayerNumber(i) * 8, layers[i]);
                }
                Marshal.WriteIntPtr(generator + GenTerrain, stub);
                try
                {
                    for (int i = 0; i < materials.Length; i++)
                    {
                        for (int typeIndex = 0; typeIndex < 6; typeIndex++) _register(generator, LayerNumber(i), typeIndex);
                    }
                    if (BattleSettings.TerrainListPadding) PadLists(generator, stub, named, season, materials.Length, lowQuality);
                }
                finally
                {
                    Marshal.WriteIntPtr(generator + GenTerrain, terrain);
                }
                _extraMaterials = materials;
                _extraLayers = layers;
                Log.Info($"terrain palettes: {materials.Length} extra textures registered, season {season}, 2048 px ones filed at {(lowQuality ? 1024 : 2048)}");
            }
            catch (Exception e)
            {
                _extraMaterials = null;
                Log.Info($"terrain palettes: extras failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>A terrain layer object on a material, as 0x428606: a zeroed 0x158 bytes (the seven texture pointers are null), the vtable, 0x62b10, then its method 1.</summary>
        private static IntPtr LayerOf(IntPtr material, int number)
        {
            if (!LayerOfMaterial.TryGetValue(material, out IntPtr layer))
            {
                layer = Marshal.AllocHGlobal(LayerObjectSize);
                for (int k = 0; k < LayerObjectSize; k += 8) Marshal.WriteInt64(layer + k, 0);
                Marshal.WriteIntPtr(layer, EngineMap.At(LayerVtable));
                _layerInit(layer);
                _layerSetup(layer, material, number);
                LayerOfMaterial[material] = layer;
            }
            return layer;
        }

        /// <summary>How many lists 0x450800 makes of n same-sized textures of 1024 px or more: a power of two off the top while more is left, none at 2 or under.</summary>
        private static int SplitLists(long n)
        {
            int k = 1;
            while (n > 0)
            {
                long top = 1;
                while (top * 2 <= n) top *= 2;
                if (top <= 2 || n - top <= 0) break;
                n -= top;
                k++;
            }
            return k;
        }

        /// <summary>0x450800 cuts a list of 1024 px or more into its powers of two, a register each, and each season files its own textures, so a season can pass t127, where the
        /// engine's compile stops at a modal box. Each kind with fill lines goes up to its next power of two on real textures no palette draws. It counts live, so what is filled in this
        /// season can't move another's count, and the filer's dedupe makes a filler already in the list cost nothing. The generator's terrain is the stub here.</summary>
        private static void PadLists(IntPtr generator, IntPtr stub, Dictionary<string, IntPtr> named, int season, int extras, bool lowQuality)
        {
            var before = Slices(generator);
            var kinds = new HashSet<(int, int, int, int)>();
            int unusable = 0, tried = 0;
            for (int i = 0; i < _plan.Fills.Count; i++)
            {
                var (format, px, name) = _plan.Fills[i];
                if (!FormatCode.TryGetValue(format, out int code)) continue;
                int filed = lowQuality && px == 2048 ? 1024 : px;
                var kind = (code, filed, filed, 0);
                kinds.Add(kind);
                if (!Slices(generator).TryGetValue(kind, out long n) || SplitLists(n) == 1) continue;
                IntPtr layer = IntPtr.Zero, texture = IntPtr.Zero;
                int number = LayerNumber(extras + i);
                if (named.TryGetValue($"{name}_{season}", out IntPtr material))
                {
                    layer = LayerOf(material, number);
                    texture = Marshal.ReadIntPtr(layer + 8);
                }
                // Filed by what the engine reads: another size or format here would start a new list.
                if (texture == IntPtr.Zero || Marshal.ReadInt32(texture + 0x324) != code || Marshal.ReadInt16(texture + 0x32c) != px || Marshal.ReadInt16(texture + 0x32e) != px)
                {
                    unusable++;
                    continue;
                }
                Marshal.WriteIntPtr(stub + 0x80 + number * 8, layer);
                _register(generator, number, 0);
                tried++;
            }
            var after = Slices(generator);
            var moved = new List<string>();
            foreach (var kind in kinds.OrderBy(k => k))
            {
                if (!after.TryGetValue(kind, out long now)) continue;
                before.TryGetValue(kind, out long was);
                moved.Add($"format {kind.Item1} {kind.Item2} px {was} -> {now}{(SplitLists(now) > 1 ? " (still split)" : "")}");
            }
            Log.Info($"terrain list padding, season {season}: {tried} fillers filed{(unusable > 0 ? $", {unusable} not usable" : "")}: " + string.Join(", ", moved));
        }

        /// <summary>The materials map: a tree with its root at +0x10, children at +0 and +8, the name at +0x20 (chars +8, length +0x10), the material at +0x40.</summary>
        private static Dictionary<string, IntPtr> ReadMaterials()
        {
            var named = new Dictionary<string, IntPtr>();
            IntPtr map = Marshal.ReadIntPtr(EngineMap.At(Materials));
            var stack = new Stack<IntPtr>();
            if (map != IntPtr.Zero && Marshal.ReadIntPtr(map + 0x10) != IntPtr.Zero) stack.Push(Marshal.ReadIntPtr(map + 0x10));
            while (stack.Count > 0)
            {
                IntPtr node = stack.Pop();
                IntPtr chars = Marshal.ReadIntPtr(node + 0x28);
                if (chars != IntPtr.Zero) named[Marshal.PtrToStringAnsi(chars, Marshal.ReadInt32(node + 0x30))] = Marshal.ReadIntPtr(node + 0x40);
                foreach (int side in new[] { 0, 8 })
                {
                    IntPtr child = Marshal.ReadIntPtr(node + side);
                    if (child != IntPtr.Zero) stack.Push(child);
                }
            }
            return named;
        }

        /// <summary>The generator's map (layer, type) -> (list, slice): a tree with its root at +0x10, children at +0 and +8, key at +0x20, value at +0x28.</summary>
        private static Dictionary<(int layer, int type), (int list, int slice)> ReadLayerMap(IntPtr generator)
        {
            var map = new Dictionary<(int, int), (int, int)>();
            var stack = new Stack<IntPtr>();
            IntPtr root = Marshal.ReadIntPtr(generator + GenLayerMap + 0x10);
            if (root != IntPtr.Zero) stack.Push(root);
            while (stack.Count > 0)
            {
                IntPtr node = stack.Pop();
                map[(Marshal.ReadInt32(node + 0x20), Marshal.ReadInt32(node + 0x24))] = (Marshal.ReadInt32(node + 0x28), Marshal.ReadInt32(node + 0x2c));
                foreach (int side in new[] { 0, 8 })
                {
                    IntPtr child = Marshal.ReadIntPtr(node + side);
                    if (child != IntPtr.Zero) stack.Push(child);
                }
            }
            return map;
        }

        /// <summary>The generator's tree of lists (root at +0x10; key at +0x20, entries of 16 bytes at +0x30..+0x38): slices by (format, width, height, part).</summary>
        private static Dictionary<(int, int, int, int), long> Slices(IntPtr generator)
        {
            var slices = new Dictionary<(int, int, int, int), long>();
            var stack = new Stack<IntPtr>();
            IntPtr root = Marshal.ReadIntPtr(generator + 0x10);
            if (root != IntPtr.Zero) stack.Push(root);
            while (stack.Count > 0)
            {
                IntPtr node = stack.Pop();
                slices[(Marshal.ReadInt32(node + 0x20), Marshal.ReadInt32(node + 0x24), Marshal.ReadInt32(node + 0x28), Marshal.ReadInt32(node + 0x2c))] = (Marshal.ReadInt64(node + 0x38) - Marshal.ReadInt64(node + 0x30)) / 16;
                foreach (int side in new[] { 0, 8 })
                {
                    IntPtr child = Marshal.ReadIntPtr(node + side);
                    if (child != IntPtr.Zero) stack.Push(child);
                }
            }
            return slices;
        }

        /// <summary>Each list's slices, in register order, by the generator's vector of keys (+0xf0..+0xf8).</summary>
        private static string ListCensus(IntPtr generator, Dictionary<int, (string name, int width, int height)> lists)
        {
            var slices = Slices(generator);
            var parts = new List<string>();
            long first = Marshal.ReadInt64(generator + 0xf0), count = (Marshal.ReadInt64(generator + 0xf8) - first) / 16;
            for (int i = 0; i < count; i++)
            {
                IntPtr key = new IntPtr(first + i * 16);
                slices.TryGetValue((Marshal.ReadInt32(key), Marshal.ReadInt32(key + 4), Marshal.ReadInt32(key + 8), Marshal.ReadInt32(key + 12)), out long n);
                parts.Add($"{(lists.TryGetValue(i, out var list) ? list.name : "list" + i)}={n}");
            }
            return string.Join(" ", parts);
        }

        /// <summary>The generator's text is done and its lists final; 0x42f050 comes next, and the nodes take their texts from the tables.</summary>
        private static void OnBuilt(IntPtr generator)
        {
            try
            {
                if (_extraMaterials == null) return;
                IntPtr terrain = Marshal.ReadIntPtr(generator + GenTerrain);
                if (terrain == IntPtr.Zero || !IsOurWorld(terrain)) return;
                IntPtr str = Marshal.ReadIntPtr(generator + 0x188);
                if (str == IntPtr.Zero) return;
                string text = Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(str + 8), Marshal.ReadInt32(str + 0x10));
                File.WriteAllText(Path.Combine(ModulePaths.Own, "terrain_header_dump.txt"), text);
                var map = ReadLayerMap(generator);
                var lists = new Dictionary<int, (string name, int width, int height)>();
                foreach (Match m in ListName.Matches(text)) lists[int.Parse(m.Groups[2].Value)] = (m.Groups[1].Value, int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value));
                Log.Info($"terrain lists, season {Marshal.ReadInt32(Marshal.ReadIntPtr(terrain + 0x68) + 0x342c)}: " + ListCensus(generator, lists));
                string wrong = CheckAgainstText(text, map, lists);
                if (wrong != null)
                {
                    Log.Info("terrain palettes: the generator's map doesn't match its text, nothing done: " + wrong);
                    return;
                }
                IntPtr scene = Marshal.ReadIntPtr(terrain + 0x68);
                int season = Marshal.ReadInt32(scene + 0x342c);
                IntPtr holders = Marshal.ReadIntPtr(scene + 0x99490);
                int worldLayers = Marshal.ReadInt32(terrain + 0x78);
                var texts = new Dictionary<int, IntPtr>();
                foreach (var kv in _plan.Palettes)
                {
                    int id = kv.Key;
                    string[] slots = kv.Value;
                    string own = Rewrite(text, slots, map, lists) + $"static const float cwe_palette_{id} = 1.0;\\\n";
                    if (!TextCache.TryGetValue(own, out IntPtr copy)) TextCache[own] = copy = TerrainPaletteTest.CopyText(str, own);
                    texts[id] = copy;
                    if (!Blocks.TryGetValue(id, out IntPtr block))
                    {
                        block = Marshal.AllocHGlobal(16 * DescriptorSize + 16);
                        Blocks[id] = block = new IntPtr((block.ToInt64() + 15) & ~15L);
                    }
                    for (int slot = 0; slot < 16; slot++)
                    {
                        IntPtr to = block + slot * DescriptorSize;
                        for (int k = 0; k < DescriptorSize; k += 8) Marshal.WriteInt64(to + k, 0);
                        string word = slots[slot];
                        int from = word[0] == 's' ? int.Parse(word.Substring(1)) : slot;
                        IntPtr material = word[0] == 'e' ? _extraMaterials[int.Parse(word.Substring(1))]
                            : from < worldLayers ? Marshal.ReadIntPtr(Marshal.ReadIntPtr(holders + from * 8) + 8 + season * 8) : IntPtr.Zero;
                        if (material != IntPtr.Zero) _describe(material, to, terrain + TerrainContext);
                    }
                }
                int placed = 0;
                foreach (var (x, y, palette) in _plan.Nodes)
                {
                    if (!texts.ContainsKey(palette) || x < 0 || y < 0 || x >= _plan.NodesX || y >= _plan.NodesY)
                    {
                        Log.Info($"terrain palettes: no node {x},{y} or palette {palette}");
                        continue;
                    }
                    int at = x * _plan.NodesY + y;
                    Marshal.WriteIntPtr(_texts + at * 8, texts[palette]);
                    Marshal.WriteIntPtr(_blocks + at * 8, Blocks[palette]);
                    Marshal.WriteInt32(_ids + at * 4, palette << PaletteShift);
                    placed++;
                }
                Marshal.WriteIntPtr(_data, terrain);
                Log.Info($"terrain palettes: {placed} nodes on {texts.Count} palettes, season {season}, {lists.Count} lists (registers to t{95 + lists.Count}, limit t127)");
            }
            catch (Exception e)
            {
                Marshal.WriteInt64(_data, 0);
                Log.Info($"terrain palettes failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>The terrain, before the engine's shader prewarm: did every node take its text, block and id?</summary>
        private static void OnTerrain(IntPtr terrain)
        {
            try
            {
                if (terrain == IntPtr.Zero || Marshal.ReadIntPtr(_data) != terrain) return;
                int good = 0, bad = 0;
                foreach (var (x, y, palette) in _plan.Nodes)
                {
                    IntPtr node = TerrainPaletteTest.FindNode(terrain, x, y);
                    int at = x * _plan.NodesY + y;
                    bool took = node != IntPtr.Zero && Marshal.ReadInt32(node + 0x18) == x && Marshal.ReadInt32(node + 0x1c) == y &&
                                Marshal.ReadIntPtr(node + 0x1e8) == Marshal.ReadIntPtr(_texts + at * 8) && Marshal.ReadIntPtr(node + 0x1f0) == Marshal.ReadIntPtr(_blocks + at * 8) &&
                                (Marshal.ReadInt32(node + 0x6c0) & ~((1 << PaletteShift) - 1)) == palette << PaletteShift;
                    if (took) { good++; continue; }
                    if (bad++ < 3 && node != IntPtr.Zero) Log.Info($"terrain palettes: node {x},{y} didn't take: fields {Marshal.ReadInt32(node + 0x18)},{Marshal.ReadInt32(node + 0x1c)}, key {Marshal.ReadInt32(node + 0x6c0):X8}");
                }
                Log.Info($"terrain palettes: {good} nodes took their palettes, {bad} didn't");
            }
            catch (Exception e)
            {
                Log.Info($"terrain palettes: check failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Each world slot's diffuse case in the text must be what the map says, or the map's reading is wrong.</summary>
        private static string CheckAgainstText(string text, Dictionary<(int layer, int type), (int list, int slice)> map, Dictionary<int, (string name, int width, int height)> lists)
        {
            Match f = TerrainPaletteTest.Function.Matches(text).Cast<Match>().FirstOrDefault(m => m.Groups[1].Value == "get_terrain_diffuse_texture");
            if (f == null) return "no diffuse function";
            int start = f.Index + f.Length, ret = text.IndexOf("return value", start, StringComparison.Ordinal);
            int seen = 0;
            foreach (Match c in TerrainPaletteTest.Case.Matches(text.Substring(start, ret - start)))
            {
                int slot = int.Parse(c.Groups[1].Value);
                Match s = SampleCase.Match(c.Groups[2].Value);
                if (!s.Success) continue;
                if (!map.TryGetValue((slot, 0), out var at) || !lists.TryGetValue(at.list, out var list)) return $"slot {slot} isn't in the map";
                if (list.name != s.Groups[1].Value || at.slice != int.Parse(s.Groups[3].Value)) return $"slot {slot}: text {s.Groups[1].Value} {s.Groups[3].Value}, map {list.name} {at.slice}";
                seen++;
            }
            return seen == 0 ? "no slot checked" : null;
        }

        /// <summary>The header with the palette's slots' cases, in every texture function and its size function.</summary>
        private static string Rewrite(string text, string[] slots, Dictionary<(int layer, int type), (int list, int slice)> map, Dictionary<int, (string name, int width, int height)> lists)
        {
            var functions = TerrainPaletteTest.Function.Matches(text).Cast<Match>().ToList();
            var result = new System.Text.StringBuilder();
            int at = 0;
            for (int f = 0; f < functions.Count; f++)
            {
                string name = functions[f].Groups[1].Value;
                bool size = name.EndsWith("_width_height", StringComparison.Ordinal);
                string kind = (size ? name.Substring(0, name.Length - "_width_height".Length) : name).Substring("get_terrain_".Length).Replace("_texture", "");
                if (!TypeOf.TryGetValue(kind, out int type)) continue;
                int start = functions[f].Index + functions[f].Length;
                int end = f + 1 < functions.Count ? functions[f + 1].Index : text.Length;
                int ret = text.IndexOf("return value", start, end - start, StringComparison.Ordinal);
                if (ret >= 0) end = ret;
                string body = text.Substring(start, end - start);
                string sampler = SampleCase.Match(body) is var first && first.Success ? first.Groups[2].Value : (type == 6 ? "linear_sampler" : "anisotropic_sampler");
                result.Append(text, at, start - at);
                result.Append(TerrainPaletteTest.Case.Replace(body, c =>
                {
                    int slot = int.Parse(c.Groups[1].Value);
                    string word = slot < 16 ? slots[slot] : "-";
                    if (word == "-") return c.Value;
                    int layer = word[0] == 'e' ? LayerNumber(int.Parse(word.Substring(1))) : int.Parse(word.Substring(1));
                    return $"case {slot}:{CaseBody(layer, type, size, sampler, map, lists)}break;";
                }));
                at = end;
            }
            result.Append(text, at, text.Length - at);
            return result.ToString();
        }

        private static string CaseBody(int layer, int type, bool size, string sampler, Dictionary<(int layer, int type), (int list, int slice)> map, Dictionary<int, (string name, int width, int height)> lists)
        {
            const string Eol = "\\\n\t\t\t";
            if (!map.TryGetValue((layer, type), out var at) || !lists.TryGetValue(at.list, out var list)) return Eol;     // no such texture: empty, as the engine writes it
            if (size) return $"{Eol}value = float2({list.width},{list.height});{Eol}";
            string sample = $"{Eol}value = {list.name}.SampleGrad({sampler}, float3(tex_coord, {at.slice}), dx, dy);{Eol}";
            if (type != 2) return sample;
            // The three forms of 0x452ac0: BC5; DXT5 of a texture flagged at +0x2e0 (red in alpha); any other.
            if (list.name.Contains("_BC5_")) return sample + $"value.xy = 2.0f * value.rg - float2(1.0f,1.0f);{Eol}value.z = sqrt(saturate(1.0f - dot(value.xy,value.xy)));{Eol}";
            if (list.name.Contains("_DXT5_") && layer >= FirstExtraLayer)
            {
                IntPtr texture = Marshal.ReadIntPtr(_extraLayers[layer - FirstExtraLayer - (layer > ByteSlot ? 1 : 0)] + 8 + type * 8);
                if (texture != IntPtr.Zero && (Marshal.ReadByte(texture + 0x2e0) & 1) != 0)
                    return sample + $"value.xy = 2.0f * value.ag - float2(1.0f,1.0f);{Eol}value.z = sqrt(saturate(1.0f - dot(value.xy,value.xy)));{Eol}";
            }
            return sample + $"value.xyz = 2.0f * value.xyz - float3(1.0f,1.0f,1.0f);{Eol}";
        }
    }
}
