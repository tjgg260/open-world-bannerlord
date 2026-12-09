r"""S1's base ring for a piece lying on its side (coordinator 11-30: a bd_barrel_heap_b's barrels lie on their sides; the top one's
end ring hung over the gap between the two under it). The live heap, seated and lifted, is proven with the tracer in
cwe_fb2\r132kits\m9\heap3.py. python -I test_s1_lying.py"""
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from fixtures import check, done  # noqa: E402
import rules  # noqa: E402

# a barrel: a cylinder of radius 0.3 m, 0.8 m long, along its local z (upright in its own model)
a = np.linspace(0, 2 * np.pi, 24, endpoint=False)
ring = np.stack([0.3 * np.cos(a), 0.3 * np.sin(a)], 1)
T = np.concatenate([np.c_[ring, np.full(24, z)] for z in np.linspace(0, 0.8, 9)])
up = np.eye(4)[:3]; up[:, 3] = (10, 20, 5)
V = rules.base_points(T, up)
check('an upright barrel: its base is its bottom end (z 5.0)', np.allclose(V[:, 2], 5.0, atol=0.02), V[:, 2])
lie = np.zeros((3, 4)); lie[:, 0] = (1, 0, 0); lie[:, 1] = (0, 0, 1); lie[:, 2] = (0, -1, 0); lie[:, 3] = (10, 20, 5.3)
check('a native piece on its side keeps its model base (its scene baseline measures that)', rules.base_points(T, lie)[:, 2].max() > 5.2)
V = rules.base_points(T, lie, lying=True)
check('a barrel on its side: its base is its lowest line in the world (z 5.0), not its upright end', V[:, 2].max() < 5.0 + 0.13 and abs(V[:, 2].min() - 5.0) < 0.02,
      (V[:, 2].min(), V[:, 2].max()))
check('... and spans its length (0.8 m along the world y, in 0.25 m cells)', np.ptp(V[:, 1]) >= 0.5, np.ptp(V[:, 1]))
tilt = np.eye(4)[:3]; c, s = np.cos(np.radians(30)), np.sin(np.radians(30))
tilt[:, 1] = (0, c, s); tilt[:, 2] = (0, -s, c); tilt[:, 3] = (0, 0, 0)
check('a piece tilted 30 degrees (on a slope) keeps its own base (its model frame)', rules.BASE_TILT > c - 0.2 and abs(tilt[2, 2]) >= rules.BASE_TILT)
check('ours lie by the world, natives by their model', rules.ours_lying(['x', 'spawn:WildernessLife']) and rules.ours_lying(['x', 'scene.xscene'])
      and not rules.ours_lying(['x', 'village_V6_3']))
done()
