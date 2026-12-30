"""Cut CC0 Freesound MP3 previews from .work/harness/heel/<id>.mp3, then tidy the sneaker steps.
Run with numpy, scipy and soundfile. See Sounds/CREDITS.md for sources.
"""
from pathlib import Path
import numpy as np
from scipy.signal import butter, resample_poly, sosfilt
import soundfile as sf

root = Path(__file__).resolve().parents[1]
assets = root/'Assets/Resources/Sounds'
preview = root.parents[1]/'.work/harness/heel'
sr = 48000

# Source, cut starts in milliseconds, duration, heel gain, RMS and peak ceiling.
banks = {
    'concrete': (753290, [3368,3967,4562,5181,5770,6403,6962,7565], 435, 0, .047, .76),
    'marble': (753288, [1056,1652,2296,2857,3442,4069,4656,5285], 480, 0, .051, .80),
    'grass': (630006, [48,368,1110,1644,2270,2750,3520,4050], 365, .18, .024, .41),
    'dirt': (705738, [2110,3250,4040,4740,5160,5540,7020,8670], 375, .26, .032, .53),
    'wood': (138123, [1170,2134,3000,4403,5227,6210,6928,7098], 355, .46, .041, .70),
    'metal': (698697, [0,1508,3011,4532,6026,7488,9009,3011], 470, .48, .044, .74),
}


def recording(source):
    with sf.SoundFile(preview/f'{source}.mp3') as f:
        rate = f.samplerate
        x = f.read(14*rate, always_2d=True).mean(axis=1)
    x = resample_poly(x, sr, rate)
    return sosfilt(butter(2, 70, 'high', fs=sr, output='sos'), x)


def cut(x, start, duration):
    y = x[start*48:(start+duration)*48].copy()
    y[:96] *= np.linspace(0, 1, 96)
    y[-1920:] *= np.linspace(1, 0, 1920)
    return y / np.max(abs(y))


def loudness(y):
    """Loudest 50 ms, in dB."""
    return 10*np.log10(np.convolve(y*y, np.ones(2400)/2400, 'valid').max())


def level(floor):
    """Bring every clip of a spiky bank to the same loudness."""
    clips = {p: sf.read(p)[0] for p in sorted(assets.glob(f'heel-{floor}-*.wav'))}
    target = np.median([loudness(y) for y in clips.values()])
    for p, y in clips.items():
        gain = min(10**((target-loudness(y))/20), .85/np.max(abs(y)))
        sf.write(p, y*gain, sr, subtype='PCM_16')


def sneakers():
    """Start step-*.wav on the impact and make the muffled carpet bank from them."""
    for p in sorted(assets.glob('step-[0-9].wav')):
        y = sf.read(p)[0]
        hit = np.argmax(abs(y) > .1*np.max(abs(y)))
        if hit > .02*sr:
            y = y[hit-144:]
            y[:96] *= np.linspace(0, 1, 96)
            sf.write(p, y, sr, subtype='PCM_16')
        soft = sosfilt(butter(2, 650, fs=sr, output='sos'), y)
        soft *= 10**((-25-loudness(soft))/20)
        soft[-960:] *= np.linspace(1, 0, 960)
        assert np.max(abs(soft)) < .85
        sf.write(assets/p.name.replace('step-', 'step-carpet-'), soft, sr, subtype='PCM_16')


def render():
    dry = recording(753290)
    strikes = [8178,8766,9379,9970,10592,11238,12472,3368]
    parts = []
    for floor, (source, starts, duration, gain, rms, ceiling) in banks.items():
        x = recording(source)
        demo = np.zeros(sr*4)
        levels = []
        for i, start in enumerate(starts):
            # Avoid adjacent contacts on the shortest intervals.
            length = min(duration, starts[i+1]-start-5) if i < 7 and starts[i+1] > start else duration
            y = cut(x, start, length)
            # Seven metal hits. Pitch the third down for a different eighth heel.
            if floor == 'metal' and i == 7:
                y = resample_poly(y, 109, 100)
            if gain:
                heel = cut(dry, strikes[i], 150)
                if floor in ('grass','dirt'):
                    heel = sosfilt(butter(2, 2300, fs=sr, output='sos'), heel)
                y[:len(heel)] += gain*heel
            y *= min(rms/np.sqrt(np.mean(y*y)), ceiling/np.max(abs(y)))
            path = assets/f'heel-{floor}-{i+1}.wav'
            sf.write(path, y, sr, subtype='PCM_16')
            z, rate = sf.read(path)
            assert rate == sr and z.ndim == 1 and np.max(abs(z)) <= ceiling+.00004
            levels.append([np.max(abs(z)), np.sqrt(np.mean(z*z)), np.argmax(abs(z)>.05*np.max(abs(z)))/48])
            n = int(sr*(.1+i*.382))
            demo[n:n+len(z)] += z
        print(floor, 'peak, RMS, onset ms', np.round([np.min(levels,0), np.max(levels,0)], 4))
        parts.append(demo)
        sf.write(preview/(floor+'.wav'), demo, sr)
    sf.write(preview/'surfaces.wav', np.concatenate(parts), sr)


if __name__ == '__main__':
    render()
    for floor in ('grass', 'dirt', 'wood'):
        level(floor)
    sneakers()
