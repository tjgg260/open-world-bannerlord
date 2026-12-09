"""The builder's ground and water samplers as picklable objects, for worker processes (flora_cells --flora-workers).

build_native_scene's ground_t and river_water were closures over the height grid H, the fine heights and the water grids: a
spawned worker (Windows has no fork) can't receive a closure, and pickling the grids themselves gives every worker its own
copy (H alone is ~270 MB on the whole map). These classes do the same arithmetic, line for line, over the same arrays (held by
reference, so the builder sees what the closures saw). Pickled, they carry file paths instead: share(folder) writes each array
once as .npy, and a worker maps it read-only (np.load mmap_mode='r'), so N workers share one copy in the page cache. The fine
heights are already memory-mapped node files (fine_heights.FineGrid), reopened by path.
"""
import os

import numpy as np


class _Shared:
    """Arrays held by reference; written to folder once on the first pickle after share(folder), mapped back on unpickling."""
    ARRAYS = ()

    def share(self, folder):
        self._folder = folder
        return self

    def __getstate__(self):
        folder = getattr(self, '_folder', None)
        if folder is None:
            raise RuntimeError(f'{type(self).__name__}: call share(folder) before sending it to a worker')
        st = dict(self.__dict__)
        os.makedirs(folder, exist_ok=True)
        for name in self.ARRAYS:
            a = st[name]
            if a is None:
                continue
            p = os.path.join(folder, f'{type(self).__name__}_{name}_{id(a):x}.npy')
            if not os.path.exists(p):
                np.save(p, np.ascontiguousarray(a))
            st[name] = ('npy', p)
        return st

    def __setstate__(self, st):
        for name in self.ARRAYS:
            v = st.get(name)
            if isinstance(v, tuple) and len(v) == 2 and v[0] == 'npy':
                st[name] = np.load(v[1], mmap_mode='r')
        self.__dict__.update(st)


class GroundT(_Shared):
    """build_native_scene's ground_t: the fine heights where a fine node exists, else the coarse grid H bilinear (scene coordinates)."""
    ARRAYS = ('H',)

    def __init__(self, fine_g, H, sp, cx0, cy0):
        self.fine_g, self.H, self.sp, self.cx0, self.cy0 = fine_g, H, sp, cx0, cy0
        self.ny_t, self.nx_t = H.shape

    def __getstate__(self):
        st = super().__getstate__()
        st['fine_g'] = ('fine', self.fine_g.dir)
        return st

    def __setstate__(self, st):
        f = st.get('fine_g')
        if isinstance(f, tuple) and f[0] == 'fine':
            import fine_heights
            d = f[1]
            st['fine_g'] = fine_heights.FineGrid(os.path.dirname(d), os.path.basename(d)[len('terrain_fine_'):])
        super().__setstate__(st)

    def __call__(self, x, y):
        h_ = self.fine_g.height(x + self.cx0, y + self.cy0)
        if h_ is not None:
            return h_
        H, sp, nx_t, ny_t = self.H, self.sp, self.nx_t, self.ny_t
        j = min(max(x / sp, 0.0), nx_t - 1.001); i = min(max(y / sp, 0.0), ny_t - 1.001)
        j0, i0 = int(j), int(i); tj, ti = j - j0, i - i0
        return float((H[i0, j0] * (1 - tj) + H[i0, j0 + 1] * tj) * (1 - ti) + (H[i0 + 1, j0] * (1 - tj) + H[i0 + 1, j0 + 1] * tj) * ti)


class PlannedWater(_Shared):
    """river_water without --flora-clear-water: the planned reaches' level Wl at the nearest vertex, else nan."""
    ARRAYS = ('Wl',)

    def __init__(self, Wl, sp):
        self.Wl, self.sp = Wl, sp

    def __call__(self, x, y):
        Wl, sp = self.Wl, self.sp
        j, i = int(round(x / sp)), int(round(y / sp))
        return float(Wl[i, j]) if 0 <= i < Wl.shape[0] and 0 <= j < Wl.shape[1] else float('nan')


class FillWater(_Shared):
    """river_water with --flora-clear-water: the higher of the fill's own level and the planned reaches' at the nearest vertex."""
    ARRAYS = ('wl_fill_', 'wl_riv_')

    def __init__(self, wl_fill_, wl_riv_, sp):
        self.wl_fill_, self.wl_riv_, self.sp = wl_fill_, wl_riv_, sp

    def __call__(self, x, y):
        wl_fill_, wl_riv_, sp = self.wl_fill_, self.wl_riv_, self.sp
        j, i = int(round(x / sp)), int(round(y / sp))
        if not (0 <= i < wl_fill_.shape[0] and 0 <= j < wl_fill_.shape[1]):
            return float('nan')
        f_ = float(wl_fill_[i, j])
        r_ = float(wl_riv_[i, j]) if wl_riv_ is not None else float('nan')
        v_ = max(f_ if np.isfinite(f_) else -np.inf, r_ if r_ == r_ else -np.inf)
        return v_ if np.isfinite(v_) else float('nan')
