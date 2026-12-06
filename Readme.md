# Unity audio watermark with DWT & DCT

An experiment to embed an inaudible watermark (a text message or an image) into audio with DWT (Discrete wavelet transform) and DCT (Discrete cosine transform).


# How it works

1. 2-level Haar DWT on the mono mixdown, keep the low-frequency band
2. Split it into 16-sample frames and apply a DCT. One frame = 64 samples = one bit
3. Project the mid-band coefficients (~1–2.4kHz) onto a key-based direction and snap that value to one of two interleaved grids, one per bit (spread-transform dither modulation)
4. Repeat the payload (with a sync word in front) until the clip ends

Extraction searches for the sync word, so it still works after the start of the audio is cut.

# Demo

Open `Assets/Scenes/SampleScene.unity` and press Play. Pick an audio clip, a payload (text or image) and the strength from the top bar. Every ▶ button plays that version of the audio. Audio clips placed in `Assets/Resources/Audio` show up in the Audio dropdown.

## Embed

Embed a text message or an image, then compare the original and watermarked audio. The difference is drawn at real scale, so it's almost a flat line, and you can play it on its own to hear how quiet it is.

-   **Strength** is the grid step, relative to how loud the music is in the neighbouring frequencies. A bigger step leaves more margin before a codec pushes a value onto the wrong grid, so the bit error rate drops, but the watermark gets louder and the SNR goes down.
-   **Payload** shows `bits × repetitions`. One bit takes 64 samples (~689 bits/s at 44.1kHz), and the payload repeats until the clip ends. Extraction adds up every repetition, so a smaller payload or a longer clip leaves more margin against attacks.

Each frame is snapped onto its grid, so the music itself doesn't cause errors. With strength 1 on a 21.3s track, the text (104 bits) fits 108 times and the 64×64 image (4096 bits) only 3 times, and both come back with no errors at about 26dB SNR.

<img src="./Documentation/EmbedText.png" width="800">

<img src="./Documentation/EmbedImage.png" width="800">

## Attack

Run the watermarked audio through real encoders at several levels and extract the payload from what comes back: Vorbis and resampling through Unity's AudioImporter, and AAC through `afconvert` (macOS only).

-   Each row is one encoder, and the attack gets harsher from left to right: Vorbis quality, AAC bitrate, and the sample rate the audio is resampled to.
-   Lossy encoders mostly throw away high frequencies and quiet details. The watermark sits around 1–2.4kHz, a range they keep, so most of it survives. Even resampling to 8000Hz keeps everything below 4kHz, so the image still comes through, just with more noise.
-   With the 64×64 image at strength 1, the lighter settings come back with almost no errors (0–1.3%). The harshest ones add noise: Vorbis 10% and 1% (6.4%), AAC 32kbps (4.0%) and 8000Hz (8.4%), because the image only fits 3 times to add up. A higher strength or a longer clip helps.

<img src="./Documentation/Attack.png" width="800">

## Crop

Drag the start–end slider to cut the audio anywhere, even off the 64-sample frame grid, and extract from what's left.

-   After a cut, the decoder doesn't know where frames start or which bit comes first. A 32-bit sync word sits in front of the payload, and extraction tries all 64 sample offsets and every position until it finds the sync word.
-   **Cut at sample** and **…mod 64** show where the kept part starts. Any value other than 0 means the cut doesn't line up with the frames, which a decoder without the sync search can't read at all.
-   **Repetitions** counts how many full copies of the payload are left. Without a codec, one copy is enough: in the screenshot, a 6.09s piece cut 49 samples off the frame grid holds just over one copy of the 64×64 image and still comes back with no errors. More copies only matter when the cut piece is also compressed.

<img src="./Documentation/Crop.png" width="800">

# Requirements

-   Unity 6000.6.11f1
-   macOS for the AAC attack (`afconvert` ships with the OS)

# Credits

-   Audio: [CoMiGo's Short Music Loops](https://comigo.itch.io/music-loops) by Cosmo Myzrail Gorynych (CC0)
-   QR code watermark from [unity-texture-watermark](https://github.com/thammin/unity-texture-watermark)

# License

[MIT](LICENSE). The audio files keep their own CC0 license.
