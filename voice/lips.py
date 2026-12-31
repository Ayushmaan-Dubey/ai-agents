# Works out the Advisor's lips. The voice knows which sound it makes and exactly when,
# so there's no guessing: "b" shuts her lips, "ah" opens them, "oo" makes them round.
import numpy as np

EARLY = 0.05  # its timings run 50 ms behind the sound. Measured on "p", "s" and vowels in 9 sentences
STEP = 0.01  # one mouth shape every 10 milliseconds, the same as MouthTrack.cs

# sound: (open, wide, round), 0 to 1
SHAPES = {}
def shape(sounds, *how):
    for s in sounds: SHAPES[s] = how

shape("ɑaɒ", 1.0, 0.25, 0.0);  shape("æ", 0.9, 0.55, 0.0);    shape("ʌɐ", 0.7, 0.25, 0.0)
shape("ɔ", 0.75, 0.0, 0.55);   shape("o", 0.5, 0.0, 0.85);     shape("uʊ", 0.25, 0.0, 1.0)
shape("ɛe", 0.6, 0.65, 0.0);   shape("ɪᵻ", 0.4, 0.6, 0.0);     shape("i", 0.3, 0.95, 0.0)
shape("ə", 0.4, 0.3, 0.0);     shape("ɜɚ", 0.4, 0.1, 0.35)
shape("pbm", 0.0, 0.0, 0.0);   shape("fv", 0.08, 0.35, 0.0)
shape("w", 0.12, 0.0, 1.0);    shape("ɹr", 0.22, 0.0, 0.5);    shape("ʃʒʧʤ", 0.18, 0.1, 0.55)
shape("sz", 0.12, 0.6, 0.0);   shape("θð", 0.22, 0.35, 0.0);   shape("tdnɾʔ", 0.2, 0.3, 0.0)
shape("l", 0.32, 0.3, 0.0);    shape("j", 0.2, 0.75, 0.0);     shape("kɡgŋx", 0.28, 0.25, 0.0)
SHUT = set("pbm")
QUIET = set(" .,!?;:—…\"()“”")
BEFORE = set("ˈˌ")   # stress marks: already moving to the next sound
AFTER = set("ːʰʲ")   # hold the last sound longer


def track(spoken, seconds):
    """spoken: (sound, start, end) in seconds. Gives open, wide and round for every 10 ms."""
    count = int(seconds / STEP) + 2
    want = np.zeros((count, 3))
    shut = np.zeros(count, bool)
    joined = []  # sounds with the marks folded in
    waiting = None
    for sound, start, end in spoken:
        start, end = max(0.0, start - EARLY), max(0.0, end - EARLY)
        if sound in BEFORE:
            if waiting is None: waiting = start
            continue
        if sound in AFTER and joined:
            joined[-1][2] = end
            continue
        if sound == "h": sound = None  # "h" uses the shape of the sound after it
        joined.append([sound, start if waiting is None else waiting, end])
        waiting = None
    for i, (sound, start, end) in enumerate(joined):
        if sound is None: sound = joined[i + 1][0] if i + 1 < len(joined) else " "
        a, b = int(round(start / STEP)), max(int(round(start / STEP)) + 1, int(round(end / STEP)))
        if sound in SHAPES: want[a:b] = SHAPES[sound]
        elif sound in QUIET or sound is None:
            # A short gap between words doesn't shut the mouth. A real pause does.
            if end - start < 0.09 and a > 0: want[a:b] = want[a - 1] * 0.6
        else: want[a:b] = (0.3, 0.3, 0.0)
        if sound in SHUT: shut[a:b] = True

    # Lips can't jump, so blend each moment with its neighbours (about 70 ms).
    blend = np.array([1, 2, 3, 4, 3, 2, 1], float); blend /= blend.sum()
    smooth = np.stack([np.convolve(want[:, k], blend, "same") for k in range(3)], 1)
    # But "p", "b" and "m" must really shut. That's what people notice most.
    away = np.full(count, 99.0)
    for i in np.flatnonzero(shut): away = np.minimum(away, np.abs(np.arange(count) - i))
    smooth *= np.clip(away / 4.0, 0, 1)[:, None]
    return np.clip(smooth, 0, 1)


def add_timings(path_in, path_out):
    """The voice works out how long each sound lasts, but keeps it to itself. This makes the file share it."""
    import shutil
    def field(number, body): return bytes([number << 3 | 2]) + size(len(body)) + body
    def size(n):
        out = b""
        while n > 127: out += bytes([n & 127 | 128]); n >>= 7
        return out + bytes([n])
    copy = field(1, b"/encoder/Clip_output_0") + field(2, b"duration") + field(3, b"share_duration") + field(4, b"Identity")
    result = field(1, b"duration") + field(2, field(1, b"\x08\x01"))  # its type: numbers with decimals
    shutil.copyfile(path_in, path_out + ".part")
    with open(path_out + ".part", "ab") as f: f.write(field(7, field(1, copy) + field(12, result)))
    import os
    os.replace(path_out + ".part", path_out)
