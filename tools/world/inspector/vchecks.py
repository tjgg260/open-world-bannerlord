"""Picture checks V1-V4 (R-132 M4; plan 8.1): rules read off a view's traced buffers (kind, identity, t), no reviewer needed.

V1 a test camera that cannot see: the eye is above the ground and outside every piece; the named subject fills 2 % or more of
   the view with trees on.
V2 sky under a building: sky or far ground straight below a building's lowest pixels.
V3 straight water edges in view: long straight runs in the water mask at eye height.
V4 a thing in the sky: an instance whose pixels touch only sky.

Each returns [(code, verdict 'ok' | 'finding', detail)]. Buffers are (h, w) arrays: kind 0 sky, 1 ground, 2 water, 3 instance."""
import numpy as np

V1_SHARE, V1_INSIDE, V1_EYE_OVER = 0.02, 0.05, 0.2
V2_PX, V2_FAR = 12, 30.0
V3_RUN = 80
V4_PX = 6


def v1(kind, ident, t, eye_z, ground_z, subject=()):
    """A tour camera: its eye over the ground, not inside a piece (many rays hitting an instance within 0.3 m), and the
    subject (instance ids) filling V1_SHARE of the view."""
    out = []
    if ground_z == ground_z and eye_z < ground_z + V1_EYE_OVER:
        out.append(('V1', 'finding', f'the eye is {ground_z - eye_z:.2f} m under the ground'))
    inside = float(((kind == 3) & (t < 0.3)).mean())
    if inside > V1_INSIDE:
        out.append(('V1', 'finding', f'the eye is inside a piece ({inside:.0%} of rays hit within 0.3 m)'))
    if len(subject):
        share = float(np.isin(ident, np.asarray(list(subject))).mean())
        if share < V1_SHARE:
            out.append(('V1', 'finding', f'the subject fills {share:.1%} of the view (under {V1_SHARE:.0%})'))
    return out or [('V1', 'ok', '')]


def v2(kind, ident, t, building_ids):
    """Building pixels whose pixel straight below is sky, or ground/water more than V2_FAR m farther."""
    out = []
    if not len(building_ids):
        return [('V2', 'ok', '')]
    B = np.isin(ident, np.asarray(list(building_ids)))
    below_k, below_t = kind[1:, :], t[1:, :]
    low = B[:-1, :] & (ident[1:, :] != ident[:-1, :])
    bad = low & ((below_k == 0) | (((below_k == 1) | (below_k == 2)) & (below_t - t[:-1, :] > V2_FAR)))
    if bad.any():
        ids, n = np.unique(ident[:-1, :][bad], return_counts=True)
        for i, c in zip(ids, n):
            if c >= V2_PX:
                out.append(('V2', 'finding', f'#{int(i)}: {int(c)} px of sky or far ground straight below it'))
    return out or [('V2', 'ok', '')]


def runs(mask, n):
    """The longest run of True along rows, columns and both diagonals."""
    best = 0
    for M in (mask, mask.T):
        for row in M:
            if row.any():
                d = np.diff(np.concatenate([[0], row.astype(np.int8), [0]]))
                s, e = np.nonzero(d == 1)[0], np.nonzero(d == -1)[0]
                best = max(best, int((e - s).max()))
    h, w = mask.shape
    for M in (mask, mask[:, ::-1]):
        for k in range(-h + n, w - n + 1):
            row = np.diagonal(M, k)
            if len(row) >= n and row.any():
                d = np.diff(np.concatenate([[0], row.astype(np.int8), [0]]))
                s, e = np.nonzero(d == 1)[0], np.nonzero(d == -1)[0]
                best = max(best, int((e - s).max()))
    return best


def v3(kind, eye=True):
    """The water mask's edge against the land (not the sky): a straight run of V3_RUN px or more (eye-height views only)."""
    if not eye:
        return [('V3', 'ok', 'not an eye view')]
    W = kind == 2
    L = (kind == 1) | (kind == 3)
    edge = np.zeros_like(W)
    edge[:, :-1] |= W[:, :-1] & L[:, 1:]
    edge[:, 1:] |= W[:, 1:] & L[:, :-1]
    edge[:-1, :] |= W[:-1, :] & L[1:, :]
    edge[1:, :] |= W[1:, :] & L[:-1, :]
    # a horizontal water line at the horizon is the far shore: only edges in the lower 2/3 of the picture count
    edge[: kind.shape[0] // 3, :] = False
    need = min(V3_RUN, kind.shape[1] // 2)
    r = runs(edge, need)
    return [('V3', 'finding', f'a straight water edge of {r} px')] if r >= need else [('V3', 'ok', '')]


def v4(kind, ident):
    """Instances whose every neighbouring pixel (not their own) is sky."""
    out = []
    I = ident
    ids = np.unique(I[I >= 0])
    if not len(ids):
        return [('V4', 'ok', '')]
    h, w = I.shape
    pad = np.full((h + 2, w + 2), -2, np.int64)
    pad[1:-1, 1:-1] = I
    kp = np.zeros((h + 2, w + 2), np.int8)
    kp[1:-1, 1:-1] = kind
    edge_ids, solid_ids = [], []
    for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
        nb = pad[1 + dy:h + 1 + dy, 1 + dx:w + 1 + dx]
        nk = kp[1 + dy:h + 1 + dy, 1 + dx:w + 1 + dx]
        m = (I >= 0) & (nb != I) & (nb != -2)
        edge_ids.append(I[m])
        solid_ids.append(I[m & (nk != 0)])
    edge = np.unique(np.concatenate(edge_ids))
    lonely = np.setdiff1d(edge, np.unique(np.concatenate(solid_ids)))
    if len(lonely):
        u, c = np.unique(I[np.isin(I, lonely)], return_counts=True)
        for i, n in zip(u, c):
            if n >= V4_PX:
                out.append(('V4', 'finding', f'#{int(i)}: {int(n)} px touching only sky'))
    return out or [('V4', 'ok', '')]
