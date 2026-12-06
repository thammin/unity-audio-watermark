# Unity audio watermark with DWT & DCT

An experiment to embed an inaudible watermark (a text message or an image) into audio with DWT (Discrete wavelet transform) and DCT (Discrete cosine transform).


# How it works

1. 2-level Haar DWT on the mono mixdown, keep the low-frequency band
2. Split it into 16-sample frames and apply a DCT. One frame = 64 samples = one bit
3. Add a small ±δ to the mid-band coefficients (~1–2.4kHz), signed by the bit and a key-based pseudo-random sequence
4. Repeat the payload (with a sync word in front) until the clip ends

Extraction searches for the sync word, so it still works after the start of the audio is cut.

# Demo

Open `Assets/Scenes/SampleScene.unity` and press Play. Pick an audio clip, a payload (text or image) and the strength from the top bar. Every ▶ button plays that version of the audio. Audio clips placed in `Assets/Resources/Audio` show up in the Audio dropdown.

## Embed

Embed a text message or an image, then compare the original and watermarked audio. The difference is drawn at real scale, so it's almost a flat line, and you can play it on its own to hear how quiet it is.

-   **Strength** is how much the watermark changes the mid-band coefficients, relative to how loud the music already is in that band. Higher strength makes each bit easier to read back, so the bit error rate drops, but the watermark gets louder and the SNR goes down.
-   **Payload** shows `bits × repetitions`. One bit takes 64 samples (~689 bits/s at 44.1kHz), and the payload repeats until the clip ends. Extraction adds up every repetition, so a smaller payload or a longer clip means more repetitions and fewer errors.

In the screenshots below, the strength (0.3) and the audio are the same. The text (104 bits) fits 108 times and comes back perfectly. The image (25×25 = 625 bits) fits only 22 times, so a few pixels come back wrong (1.0%).

<img src="./Documentation/EmbedText.png" width="800">

<img src="./Documentation/EmbedImage.png" width="800">

## Attack

Run the watermarked audio through real encoders at several levels and extract the payload from what comes back: Vorbis and resampling through Unity's AudioImporter, and AAC through `afconvert` (macOS only).

-   Each row is one encoder, and the attack gets harsher from left to right: Vorbis quality, AAC bitrate, and the sample rate the audio is resampled to.
-   Lossy encoders mostly throw away high frequencies and quiet details. The watermark sits around 1–2.4kHz, a range they keep, so most of it survives. Even resampling to 8000Hz keeps everything below 4kHz.
-   The bit error rate starts from what the Embed tab shows without any attack (1.0% here). The harshest settings only add a little on top: 3.5% for AAC 32kbps and 3.0% for 8000Hz, and the QR code is still readable.

<img src="./Documentation/Attack.png" width="800">

## Crop

Drag the start–end slider to cut the audio anywhere, even off the 64-sample frame grid, and extract from what's left.

-   After a cut, the decoder doesn't know where frames start or which bit comes first. A 32-bit sync word sits in front of the payload, and extraction tries all 64 sample offsets and every position until it finds the sync word.
-   **Cut at sample** and **…mod 64** show where the kept part starts. Any value other than 0 means the cut doesn't line up with the frames, which a decoder without the sync search can't read at all.
-   **Repetitions** counts how many full copies of the payload are left. A shorter piece has fewer copies to add up, so the error rate rises. In the screenshot, 8.37s keeps 8 of the 22 copies and comes back at 6.7%.

<img src="./Documentation/Crop.png" width="800">

# Requirements

-   Unity 6000.6.11f1
-   macOS for the AAC attack (`afconvert` ships with the OS)

# Credits

-   Audio: [CoMiGo's Short Music Loops](https://comigo.itch.io/music-loops) by Cosmo Myzrail Gorynych (CC0)
-   QR code watermark from [unity-texture-watermark](https://github.com/thammin/unity-texture-watermark)

# License

[MIT](LICENSE). The audio files keep their own CC0 license.
