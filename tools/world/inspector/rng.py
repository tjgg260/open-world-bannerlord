""".NET Framework's System.Random and string.GetHashCode, bit for bit (R-132 M7): the game runs on .NET Framework 4.x, 64-bit, and the
fixed-place spawners seed their choices with these (spawned.py). Reference values: Windows PowerShell 5.1 (a Framework 4.x, 64-bit
host), test_m7.py. dotnet 9 is NOT a reference for the hash (it randomizes string hashes per process)."""

MBIG, MSEED = 2147483647, 161803398


def _i32(v):
    v &= 0xFFFFFFFF
    return v - 0x100000000 if v >= 0x80000000 else v


def string_hash(s):
    """String.GetHashCode, .NET Framework 4.x on 64-bit (the non-randomized one): two djb2 lanes over the chars (UTF-16 code units)."""
    u = s.encode('utf-16-le')
    cs = [u[i] | (u[i + 1] << 8) for i in range(0, len(u), 2)] + [0, 0]
    h1 = h2 = 5381
    i = 0
    while cs[i] != 0:
        h1 = _i32(((h1 << 5) + h1) ^ cs[i])
        if cs[i + 1] == 0:
            break
        h2 = _i32(((h2 << 5) + h2) ^ cs[i + 1])
        i += 2
    return _i32(h1 + h2 * 1566083941)


class Random:
    """System.Random(int seed): Knuth's subtractive generator as the Framework writes it."""

    def __init__(self, seed):
        seed = _i32(seed)
        sub = MBIG if seed == -2147483648 else abs(seed)
        a = [0] * 56
        mj = MSEED - sub
        a[55] = mj
        mk = 1
        for i in range(1, 55):
            ii = (21 * i) % 55
            a[ii] = mk
            mk = mj - mk
            if mk < 0:
                mk += MBIG
            mj = a[ii]
        for _k in range(1, 5):
            for i in range(1, 56):
                a[i] -= a[1 + (i + 30) % 55]
                if a[i] < 0:
                    a[i] += MBIG
        self.a, self.inext, self.inextp = a, 0, 21

    def _sample_int(self):
        i, j = self.inext + 1, self.inextp + 1
        if i >= 56:
            i = 1
        if j >= 56:
            j = 1
        r = self.a[i] - self.a[j]
        if r == MBIG:
            r -= 1
        if r < 0:
            r += MBIG
        self.a[i] = r
        self.inext, self.inextp = i, j
        return r

    def sample(self):
        return self._sample_int() * (1.0 / MBIG)

    def next(self, a=None, b=None):
        """Next(), Next(max), Next(min, max)."""
        if a is None:
            return self._sample_int()
        if b is None:
            if a < 0:
                raise ValueError('maxValue < 0')
            return int(self.sample() * a)
        if a > b:
            raise ValueError('minValue > maxValue')
        rng = b - a
        if rng <= 2147483647:
            return int(self.sample() * rng) + a
        r = self._sample_int()                            # GetSampleForLargeRange
        if self._sample_int() % 2 == 0:
            r = -r
        d = (r + 2147483646.0) / 4294967293.0
        return int(d * rng) + a

    def next_double(self):
        return self.sample()


def list_capacity(n):
    """A List<T>'s array length after n Add calls from empty (4, then doubling)."""
    if n == 0:
        return 0
    c = 4
    while c < n:
        c *= 2
    return c


def _floor_log2(n):
    r = 0
    while n >= 1:
        r += 1
        n //= 2
    return r


def list_sort(items, cmp, capacity=None):
    """List<T>.Sort(Comparison<T>) on .NET Framework 4.5+: ArraySortHelper's IntrospectiveSort, in place, returning items. Its depth
    limit is 2 * FloorLog2 of the backing ARRAY's length (the list's capacity), as the Framework writes it. Unstable, like .NET's:
    equal items come out in .NET's order."""
    a = items
    n = len(a)
    if n < 2:
        return a

    def swap_if_greater(i, j):
        if i != j and cmp(a[i], a[j]) > 0:
            a[i], a[j] = a[j], a[i]

    def insertion(lo, hi):
        for i in range(lo, hi):
            j, t = i, a[i + 1]
            while j >= lo and cmp(t, a[j]) < 0:
                a[j + 1] = a[j]
                j -= 1
            a[j + 1] = t

    def down_heap(i, m, lo):
        d = a[lo + i - 1]
        while i <= m >> 1:
            child = 2 * i
            if child < m and cmp(a[lo + child - 1], a[lo + child]) < 0:
                child += 1
            if not cmp(d, a[lo + child - 1]) < 0:
                break
            a[lo + i - 1] = a[lo + child - 1]
            i = child
        a[lo + i - 1] = d

    def heapsort(lo, hi):
        m = hi - lo + 1
        for i in range(m >> 1, 0, -1):
            down_heap(i, m, lo)
        for i in range(m, 1, -1):
            a[lo], a[lo + i - 1] = a[lo + i - 1], a[lo]
            down_heap(1, i - 1, lo)

    def partition(lo, hi):
        mid = lo + ((hi - lo) >> 1)
        swap_if_greater(lo, mid)
        swap_if_greater(lo, hi)
        swap_if_greater(mid, hi)
        pivot = a[mid]
        a[mid], a[hi - 1] = a[hi - 1], a[mid]
        left, right = lo, hi - 1
        while left < right:
            left += 1
            while cmp(a[left], pivot) < 0:
                left += 1
            right -= 1
            while cmp(pivot, a[right]) < 0:
                right -= 1
            if left >= right:
                break
            a[left], a[right] = a[right], a[left]
        a[left], a[hi - 1] = a[hi - 1], a[left]
        return left

    def intro(lo, hi, depth):
        while hi > lo:
            size = hi - lo + 1
            if size <= 16:
                if size == 1:
                    return
                if size == 2:
                    swap_if_greater(lo, hi)
                    return
                if size == 3:
                    swap_if_greater(lo, hi - 1)
                    swap_if_greater(lo, hi)
                    swap_if_greater(hi - 1, hi)
                    return
                insertion(lo, hi)
                return
            if depth == 0:
                heapsort(lo, hi)
                return
            depth -= 1
            p = partition(lo, hi)
            intro(p + 1, hi, depth)
            hi = p - 1
    intro(0, n - 1, 2 * _floor_log2(capacity if capacity is not None else list_capacity(n)))
    return a
