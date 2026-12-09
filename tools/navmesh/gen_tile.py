"""Generate a Bannerlord NMG9 navmesh tile from a height grid.

Faces are CCW quads seen from +Z and edges are unique per vertex pair, matching every shipped NMG9 file.
Face ints are (2, 0, groupId, 0, -1) and the face flag byte is 0. The trailer is u32 32 plus 256 zero bytes.

Usage: python -I gen_tile.py out.bin [--size 128] [--res 32] [--group 1] [--flat]
"""
import argparse, math, os, struct, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import nmg

TRAILER = struct.pack('<I', 32) + bytes(256)


def grid_to_navmesh(heights, res, quad, group_id, walkable=None, max_slope_deg=40.0, border_group=None):
    """heights: (res+1)^2 row-major list (y rows, x cols), local coords from (0,0). walkable(i,j)->bool optional.
    border_group: if set, quads on the tile's outer ring get this face group instead of group_id, so the streamer can
    attach only the ring as *connected* (cheap) and the interior unconnected."""
    n = res + 1
    m = nmg.NavMesh()
    m.trailer = TRAILER
    max_rise = math.tan(math.radians(max_slope_deg)) * quad
    used = {}

    def vid(i, j):
        k = j * n + i
        if k not in used:
            used[k] = len(m.vertices)
            m.vertices.append((i * quad, j * quad, heights[k]))
        return used[k]

    edge_ids = {}

    def eid(a, b):
        key = (a, b) if a < b else (b, a)
        if key not in edge_ids:
            edge_ids[key] = len(m.edges)
            m.edges.append((-1, a, b, -1, -1, 0))
        return edge_ids[key]

    for j in range(res):
        for i in range(res):
            hs = [heights[j * n + i], heights[j * n + i + 1], heights[(j + 1) * n + i + 1], heights[(j + 1) * n + i]]
            if max(hs) - min(hs) > max_rise * 1.42:
                continue
            if walkable and not walkable(i, j):
                continue
            # CCW from +Z: (i,j) -> (i+1,j) -> (i+1,j+1) -> (i,j+1)
            vs = [vid(i, j), vid(i + 1, j), vid(i + 1, j + 1), vid(i, j + 1)]
            es = [eid(vs[k], vs[(k + 1) % 4]) for k in range(4)]
            g = border_group if border_group is not None and (i in (0, res - 1) or j in (0, res - 1)) else group_id
            m.faces.append(dict(verts=vs, edges=es, ints=(2, 0, g, 0, -1), flag=0))
    return m


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('out')
    ap.add_argument('--size', type=float, default=128.0)
    ap.add_argument('--res', type=int, default=32)
    ap.add_argument('--group', type=int, default=1)
    ap.add_argument('--flat', action='store_true')
    a = ap.parse_args()
    q = a.size / a.res
    n = a.res + 1
    heights = [0.0 if a.flat else 3.0 * math.sin(i * q / 23.0) * math.cos(j * q / 31.0) for j in range(n) for i in range(n)]
    m = grid_to_navmesh(heights, a.res, q, a.group)
    data = nmg.write(m)
    assert nmg.write(nmg.read(data)) == data
    with open(a.out, 'wb') as f:
        f.write(data)
    print(f'wrote {a.out}: {len(m.vertices)} verts, {len(m.edges)} edges, {len(m.faces)} faces, {len(data)} bytes')


if __name__ == '__main__':
    main()
