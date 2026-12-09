using System;

namespace CalradiaWorldEngine
{
    /// <summary>15a (S5 12-01): TerrainLodScalePatch's bytes and the scale they compute, as pure data (xUnit TerrainLodScaleRulesTests).</summary>
    public static class TerrainLodScaleRules
    {
        // pass: mov ecx,10; sub ecx,r8d; shl edx,cl; cvtsi2ss xmm0,rax; mov rax,[r10+0x10]; movss [r10+0x388],xmm0; movd xmm0,edx; cvtdq2ps xmm0,xmm0
        public static readonly byte[] PassOriginal =
        {
            0xb9, 0x0a, 0x00, 0x00, 0x00, 0x41, 0x2b, 0xc8, 0xd3, 0xe2, 0xf3, 0x48, 0x0f, 0x2a, 0xc0, 0x49, 0x8b, 0x42, 0x10,
            0xf3, 0x41, 0x0f, 0x11, 0x82, 0x88, 0x03, 0x00, 0x00, 0x66, 0x0f, 0x6e, 0xc2, 0x0f, 0x5b, 0xc0,
        };
        // cvtsi2ss xmm0,rax; mov rax,[r10+0x10]; movss [r10+0x388],xmm0; mov edx,137; sub edx,r8d; shl edx,23; movd xmm0,edx; xchg ax,ax
        public static readonly byte[] PassPatched =
        {
            0xf3, 0x48, 0x0f, 0x2a, 0xc0, 0x49, 0x8b, 0x42, 0x10, 0xf3, 0x41, 0x0f, 0x11, 0x82, 0x88, 0x03, 0x00, 0x00,
            0xba, 0x89, 0x00, 0x00, 0x00, 0x44, 0x29, 0xc2, 0xc1, 0xe2, 0x17, 0x66, 0x0f, 0x6e, 0xc2, 0x66, 0x90,
        };
        // balance: mov eax,10; sub eax,ecx; movzx ecx,al; mov rax,[r8+0x10]; shl edx,cl; movss [r8+0x388],xmm0; movd xmm0,edx; cvtdq2ps xmm0,xmm0
        public static readonly byte[] BalanceOriginal =
        {
            0xb8, 0x0a, 0x00, 0x00, 0x00, 0x2b, 0xc1, 0x0f, 0xb6, 0xc8, 0x49, 0x8b, 0x40, 0x10, 0xd3, 0xe2,
            0xf3, 0x41, 0x0f, 0x11, 0x80, 0x88, 0x03, 0x00, 0x00, 0x66, 0x0f, 0x6e, 0xc2, 0x0f, 0x5b, 0xc0,
        };
        // mov rax,[r8+0x10]; movss [r8+0x388],xmm0; mov edx,137; sub edx,ecx; shl edx,23; movd xmm0,edx; nop dword [rax+rax]
        public static readonly byte[] BalancePatched =
        {
            0x49, 0x8b, 0x40, 0x10, 0xf3, 0x41, 0x0f, 0x11, 0x80, 0x88, 0x03, 0x00, 0x00, 0xba, 0x89, 0x00, 0x00, 0x00,
            0x29, 0xca, 0xc1, 0xe2, 0x17, 0x66, 0x0f, 0x6e, 0xc2, 0x0f, 0x1f, 0x44, 0x00, 0x00,
        };

        /// <summary>The scale both patched sites write for a level, as the float the engine's code then multiplies by the parent's
        /// +0x28 (pure, for the tests): the bit pattern (137 - level) &lt;&lt; 23.</summary>
        public static float Scale(int level) => BitConverter.ToSingle(BitConverter.GetBytes((137 - level) << 23), 0);

        // The 15a crash (both pair arms, 0xC0000005 at Native+0x60C92 reading 0x1B8, at the environment probe's refresh): the probe
        // pass (canon 0x1afc40) draws one mesh per terrain level from a fixed engine table -- count = the highest node level
        // (+0x28) over the terrain's node map, mesh i = [[image+0xda0200]+0xc08+8i] -- and the table has 10. A node at 11 (physics)
        // or 12 reads entry 10: null, and 0x60c50 reads null+0x1b8. Site canon 0x1b0201 (13 bytes, no branch lands inside but at
        // its start): movsxd r15,r8d; test r8d,r8d; jle skip(+0x30); mov ebx,0xc08.
        public const int ProbeCap = 10;
        public static readonly byte[] ProbeOriginal = { 0x4d, 0x63, 0xf8, 0x45, 0x85, 0xc0, 0x7e, 0x28, 0xbb, 0x08, 0x0c, 0x00, 0x00 };

        /// <summary>How many of the table's meshes the patched probe pass draws for the highest node level (pure, for the tests).</summary>
        public static int ProbeCount(int maxLevel) => Math.Min(maxLevel, ProbeCap);

        /// <summary>The stub at <paramref name="stub"/>: movsxd r15,r8d; cmp r15,10; jle +6; mov r15d,10; test r15,r15; jle skip;
        /// mov ebx,0xc08; jmp loop. Same registers as the engine's code leaves them, with the count capped at 10 (a count at or
        /// below 0 skips as before, rbx untouched).</summary>
        public static byte[] ProbeStub(long stub, long skip, long loop)
        {
            var c = new System.Collections.Generic.List<byte>
            {
                0x4d, 0x63, 0xf8,                               // movsxd r15, r8d
                0x49, 0x83, 0xff, (byte)ProbeCap,               // cmp r15, 10
                0x7e, 0x06,                                     // jle +6
                0x41, 0xbf, (byte)ProbeCap, 0x00, 0x00, 0x00,   // mov r15d, 10
                0x4d, 0x85, 0xff,                               // test r15, r15
                0x0f, 0x8e,                                     // jle skip
            };
            c.AddRange(BitConverter.GetBytes(checked((int)(skip - (stub + c.Count + 4)))));
            c.AddRange(new byte[] { 0xbb, 0x08, 0x0c, 0x00, 0x00 });   // mov ebx, 0xc08
            c.Add(0xe9);                                               // jmp loop
            c.AddRange(BitConverter.GetBytes(checked((int)(loop - (stub + c.Count + 4)))));
            return c.ToArray();
        }

        /// <summary>The 13 bytes at the site: jmp stub, then 8 nops (never run: the stub jumps back past them).</summary>
        public static byte[] ProbeJump(long site, long stub)
        {
            var c = new System.Collections.Generic.List<byte> { 0xe9 };
            c.AddRange(BitConverter.GetBytes(checked((int)(stub - (site + 5)))));
            while (c.Count < ProbeOriginal.Length) c.Add(0x90);
            return c.ToArray();
        }

    }
}
