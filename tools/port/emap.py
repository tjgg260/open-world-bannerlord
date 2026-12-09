"""EngineMap.Rva in Python: read an EngineMaps/<stamp>.bin (gen_engine_map.py / compose_map.py) and map canon RVAs.
Hand overrides in EngineMap.cs are not read here: use a table from compose_map.py, which bakes them into its sites.
"""
import bisect, struct


class EngineTable:
    def __init__(self, path):
        r = open(path, 'rb').read()
        magic, ver, self.canon, self.stamp, self.size = struct.unpack_from('<4sIIII', r, 0)
        assert magic == b'CWEM', path
        o = 20
        nf, = struct.unpack_from('<I', r, o); o += 4
        f = [struct.unpack_from('<III', r, o + 12 * i) for i in range(nf)]; o += 12 * nf
        nd, = struct.unpack_from('<I', r, o); o += 4
        d = [struct.unpack_from('<II', r, o + 8 * i) for i in range(nd)]; o += 8 * nd
        self.sites = {}
        if ver >= 2:
            ns, = struct.unpack_from('<I', r, o); o += 4
            for i in range(ns):
                c, t = struct.unpack_from('<ii', r, o + 8 * i); self.sites[c] = t
        self.fb = [x[0] for x in f]; self.fe = [x[1] for x in f]; self.fn = [x[2] for x in f]
        self.dc = [x[0] for x in d]; self.dt = [x[1] for x in d]

    def rva(self, c, strict=False):
        """The build's RVA for canon c, or None. strict: no same-delta interpolation (exact sites, functions, exact data)."""
        if c in self.sites: return self.sites[c]
        i = bisect.bisect_right(self.fb, c) - 1
        if i >= 0 and c < self.fe[i]: return self.fn[i] + (c - self.fb[i])
        if i >= 0 and self.fe[i] <= c < self.fe[i] + 16: return None
        d = bisect.bisect_left(self.dc, c)
        if d < len(self.dc) and self.dc[d] == c: return self.dt[d]
        if strict: return None
        if 0 < d < len(self.dc):
            below, above = self.dt[d - 1] - self.dc[d - 1], self.dt[d] - self.dc[d]
            if below == above and self.dc[d] - self.dc[d - 1] < 0x10000: return c + below
        return None
