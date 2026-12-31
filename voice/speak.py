# The Advisor's natural voice (Kokoro). Runs on the Mac, with no internet and no cost.
# Unity starts this once and keeps it running, so the voice is already loaded when she needs it.
# It reads commands from Unity, one per line, and saves each sentence as a sound file.
#   make <id> <file> <words>    calm    hurry <id>       (separated by tabs)
# It answers: ready    speaker <bluetooth or other>    done <id> <seconds it took> <seconds of sound>    failed <id> <why>
import json, os, subprocess, sys, threading, time, wave

import numpy as np
import onnxruntime
from kokoro_onnx import Kokoro

import lips

HERE = os.path.dirname(os.path.abspath(__file__))
PAUSE = 0.25  # quiet at the end of each sentence, in seconds


def load():
    how = onnxruntime.SessionOptions()
    how.intra_op_num_threads = max(2, min(6, (os.cpu_count() or 4) // 2))  # leaves room for Unity
    engine = onnxruntime.InferenceSession(os.path.join(HERE, "kokoro-timed.onnx"), how, providers=["CPUExecutionProvider"])
    return Kokoro.from_session(engine, os.path.join(HERE, "voices-v1.0.bin"))


def make(kokoro, words, path, voice, speed):
    sound, rate, spoken = kokoro.create_timed(words, voice=voice, speed=speed, lang="en-gb" if voice.startswith("b") else "en-us",
                                              sentence_pause=0, clause_pause=0)
    mouth = lips.track([(s.phoneme, s.start, s.end) for s in spoken], len(sound) / rate)
    with open(path + ".lips", "wb") as f: f.write((mouth * 255).astype(np.uint8).tobytes())  # open, wide, round, every 10 ms
    sound = np.concatenate([sound, np.zeros(int(rate * PAUSE), dtype=np.float32)])
    data = (np.clip(sound, -1, 1) * 32767).astype("<i2").tobytes()
    with wave.open(path + ".part", "wb") as f:
        f.setnchannels(1); f.setsampwidth(2); f.setframerate(rate); f.writeframes(data)
    os.replace(path + ".part", path)  # the file only appears once it's complete
    return len(sound) / rate


def answer(*parts):
    print("\t".join(str(p).replace("\t", " ").replace("\n", " ") for p in parts), flush=True)


def watch_speaker():
    """AirPods play sound late and the Mac's own speakers don't, so her lips need to know which one you're using."""
    last = ""
    while True:
        try:
            found = json.loads(subprocess.run(["system_profiler", "SPAudioDataType", "-json"], capture_output=True, timeout=15).stdout)
            now = last
            for group in found["SPAudioDataType"]:
                for d in group.get("_items", []):
                    if d.get("coreaudio_default_audio_output_device") == "spaudio_yes":
                        now = "bluetooth" if "bluetooth" in d.get("coreaudio_device_transport", "").lower() else "other"
            if now != last: answer("speaker", now)
            last = now
        except Exception:
            pass
        time.sleep(15)


def main():
    voice = sys.argv[1] if len(sys.argv) > 1 else "af_heart"
    speed = float(sys.argv[2]) if len(sys.argv) > 2 else 1.05
    jobs, order, wake = [], [0], threading.Condition()  # a job: [is it urgent, order, id, file, words]

    def listen():
        for raw in sys.stdin.buffer:
            part = raw.decode("utf-8", "replace").rstrip("\r\n").split("\t")
            with wake:
                if part[0] == "make" and len(part) == 4:
                    order[0] += 1
                    jobs.append([1, order[0], part[1], part[2], part[3]])
                elif part[0] == "calm":
                    for j in jobs: j[0] = 1
                elif part[0] == "hurry" and len(part) == 2:
                    for j in jobs:
                        if j[2] == part[1]:
                            order[0] += 1
                            j[0], j[1] = 0, order[0]
                wake.notify()
        os._exit(0)  # Unity stopped

    threading.Thread(target=listen, daemon=True).start()
    threading.Thread(target=watch_speaker, daemon=True).start()
    kokoro = load()
    kokoro.create("Hi.", voice=voice)  # the first one is slow, so get it out of the way
    answer("ready")
    while True:
        with wake:
            while not jobs: wake.wait()
            job = min(jobs, key=lambda j: (j[0], j[1]))
            jobs.remove(job)
        began = time.time()
        try:
            length = make(kokoro, job[4], job[3], voice, speed)
            answer("done", job[2], round(time.time() - began, 2), round(length, 2))
        except Exception as e:
            answer("failed", job[2], e)


if len(sys.argv) > 1 and sys.argv[1] == "test":  # used by setup.sh
    began = time.time()
    k = load()
    k.create("Hi.", voice="af_heart")
    print("Loaded in %.1f seconds." % (time.time() - began))
    for i, words in enumerate(["Hey! I'm your advisor.", "Those cables are all over the desk. Want to sort them out?"]):
        began = time.time()
        length = make(k, words, os.path.join(HERE, "test%d.wav" % i), "af_heart", 1.05)
        print("Made %.1f seconds of speech in %.1f seconds." % (length, time.time() - began))
elif __name__ == "__main__":
    main()
