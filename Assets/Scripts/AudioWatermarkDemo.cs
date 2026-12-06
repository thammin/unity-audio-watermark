using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

public class AudioWatermarkDemo : MonoBehaviour
{
    public enum PayloadType { Text, Image }

    public PayloadType payloadType = PayloadType.Text;
    public string message = "Hello, Unity!";
    public Texture2D watermark;

    [Range(0.25f, 3f)] public float strength = 1f;
    public int key = 1234;

    private enum Page { Embed, Attack, Crop }

    private static readonly (Attack attack, string name, string unit, int[] levels)[] AttackMatrix =
    {
        (Attack.UnityVorbis, "Vorbis", "%", new[] { 100, 50, 10, 1 }),
        (Attack.AfconvertAAC, "AAC", "kbps", new[] { 256, 128, 64, 32 }),
        (Attack.UnityResample, "Resample", "Hz", new[] { 32000, 22050, 16000, 8000 }),
    };

    private class AttackCell
    {
        public Attack Attack;
        public int Level;
        public Button Play;
        public Label Result;
        public Label Text;
        public Image Image;
        public AudioClip Clip;
    }

    private class AttackResult
    {
        public float[] Attacked;
        public int Rate;
        public bool[] Recovered;
        public float BitErrorRate;
    }

    private AudioClip[] clips;
    private AudioClip source;
    private AudioSource audioSource;
    private AudioClip watermarkedClip;
    private AudioClip differenceClip;
    private AudioClip cropClip;

    private VisualElement root;
    private Page page;
    private IVisualElementScheduledItem pendingRun;
    private IVisualElementScheduledItem pendingCrop;
    private Button playingButton;
    private readonly List<AttackCell> attackCells = new();

    // Kept from the last embed so the attack and crop tabs can run later
    private float[] markedInterleaved;
    private int channels;
    private int sampleRate;
    private bool[] bits;
    private bool isAttackStale = true;
    private bool isCropStale = true;
    private Coroutine attackRoutine;
    private Vector2 cropRange = new(0, 1);

    void Start()
    {
        audioSource = gameObject.AddComponent<AudioSource>();
        clips = Resources.LoadAll<AudioClip>("Audio");
        source = clips.FirstOrDefault();
        CreateUI();
        Run();
    }

    void Update()
    {
        if (playingButton != null && !audioSource.isPlaying)
            StopPlayback();
    }

    private void CreateUI()
    {
        // Created in code so the project needs no hand-made PanelSettings asset
        var panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
        panelSettings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UnityDefaultRuntimeTheme");
        panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        panelSettings.referenceResolution = new Vector2Int(1600, 900);

        var document = gameObject.AddComponent<UIDocument>();
        document.panelSettings = panelSettings;
        document.visualTreeAsset = Resources.Load<VisualTreeAsset>("AudioWatermarkDemo");
        root = document.rootVisualElement;

        var audioField = root.Q<DropdownField>("audio");
        audioField.choices = clips.Select(clip => clip.name).ToList();
        Bind(audioField, source != null ? source.name : "", value => source = clips.First(clip => clip.name == value));

        var payloadField = root.Q<EnumField>("payload");
        payloadField.Init(payloadType);
        Bind<Enum>(payloadField, payloadType, value => payloadType = (PayloadType)value);
        Bind(root.Q<TextField>("message"), message, value => message = value);
        var strengthField = root.Q<Slider>("strength");
        strengthField.label = $"Strength {strength:F2}";
        Bind(strengthField, strength, value =>
        {
            strength = value;
            strengthField.label = $"Strength {value:F2}";
        });

        var cropField = root.Q<MinMaxSlider>("crop-range");
        cropField.SetValueWithoutNotify(cropRange);
        cropField.RegisterValueChangedCallback(e =>
        {
            cropRange = e.newValue;
            UpdateCropView();
            pendingCrop?.Pause();
            pendingCrop = root.schedule.Execute(RunCrop).StartingIn(300);
        });

        foreach (Page value in Enum.GetValues(typeof(Page)))
            root.Q<Button>($"tab-{value.ToString().ToLower()}").clicked += () => SelectPage(value);

        BindPlayButton(root.Q<Button>("play-original"), () => source);
        BindPlayButton(root.Q<Button>("play-watermarked"), () => watermarkedClip);
        BindPlayButton(root.Q<Button>("play-difference"), () => differenceClip);
        BindPlayButton(root.Q<Button>("play-crop"), () => cropClip);

        CreateAttackGrid();
        SelectPage(Page.Embed);
        UpdateVisibility();
    }

    private void CreateAttackGrid()
    {
        var grid = root.Q("attack-grid");

        foreach (var (attack, name, unit, levels) in AttackMatrix)
        {
            var row = new VisualElement();
            row.AddToClassList("attack-row");
            row.Add(CreateLabel(name, "attack-row__title"));

            foreach (var level in levels)
            {
                var cell = new AttackCell
                {
                    Attack = attack,
                    Level = level,
                    Play = new Button { text = "▶" },
                    Result = CreateLabel("", "attack-cell__result"),
                    Text = CreateLabel("", "attack-cell__text"),
                    Image = new Image(),
                };
                cell.Play.AddToClassList("play");
                cell.Play.AddToClassList("play--small");
                cell.Image.AddToClassList("attack-cell__image");
                BindPlayButton(cell.Play, () => cell.Clip);

                var header = CreateElement("card__header");
                header.Add(CreateLabel($"{level}{unit}", "attack-cell__title"));
                header.Add(cell.Play);

                var element = CreateElement("attack-cell");
                element.Add(header);
                element.Add(cell.Text);
                element.Add(cell.Image);
                element.Add(cell.Result);
                row.Add(element);
                attackCells.Add(cell);
            }

            grid.Add(row);
        }
    }

    /// <summary>
    /// Every change re-runs the pipeline, debounced so dragging a slider doesn't re-encode on every frame.
    /// </summary>
    private void Bind<T>(BaseField<T> field, T value, Action<T> setter)
    {
        field.SetValueWithoutNotify(value);
        field.RegisterValueChangedCallback(e =>
        {
            setter(e.newValue);
            UpdateVisibility();
            pendingRun?.Pause();
            pendingRun = root.schedule.Execute(Run).StartingIn(300);
        });
    }

    private void SelectPage(Page selected)
    {
        page = selected;
        foreach (Page value in Enum.GetValues(typeof(Page)))
        {
            var name = value.ToString().ToLower();
            root.Q<Button>($"tab-{name}").EnableInClassList("tab--selected", value == selected);
            SetVisible($"{name}-page", value == selected);
        }
        StopPlayback();

        if (page == Page.Attack && isAttackStale)
            StartAttacks();
        if (page == Page.Crop && isCropStale)
            RunCrop();
    }

    private void UpdateVisibility()
    {
        var isText = payloadType == PayloadType.Text;
        SetVisible("message", isText);
        foreach (var prefix in new[] { "embed", "crop" })
        {
            SetVisible($"{prefix}-text-before", isText);
            SetVisible($"{prefix}-text-after", isText);
            SetVisible($"{prefix}-image-before", !isText);
            SetVisible($"{prefix}-image-after", !isText);
        }

        foreach (var cell in attackCells)
        {
            cell.Text.style.display = isText ? DisplayStyle.Flex : DisplayStyle.None;
            cell.Image.style.display = isText ? DisplayStyle.None : DisplayStyle.Flex;
        }
    }

    private void SetVisible(string name, bool visible)
    {
        root.Q(name).style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private void BindPlayButton(Button button, Func<AudioClip> getClip)
    {
        button.clicked += () =>
        {
            var wasPlaying = playingButton == button;
            StopPlayback();
            if (wasPlaying || getClip() == null) return;

            audioSource.clip = getClip();
            audioSource.Play();
            playingButton = button;
            button.text = "■";
            button.AddToClassList("play--playing");
        };
    }

    private void StopPlayback()
    {
        audioSource.Stop();
        if (playingButton == null) return;

        playingButton.text = "▶";
        playingButton.RemoveFromClassList("play--playing");
        playingButton = null;
    }

    private void Run()
    {
        StopPlayback();

        if (source == null)
        {
            ShowError("embed", "Put an AudioClip in Resources/Audio.");
            return;
        }

        // The clips don't preload their audio data, and GetData needs it loaded
        source.LoadAudioData();

        channels = source.channels;
        sampleRate = source.frequency;
        var interleaved = new float[source.samples * channels];
        source.GetData(interleaved, 0);
        var mono = AudioUtility.ToMono(interleaved, channels);

        bits = CreateBits();
        var repetitions = AudioWatermark.Repetitions(mono.Length, bits.Length);
        if (bits.Length == 0 || repetitions == 0)
        {
            ShowError("embed", $"Payload is {bits.Length} bits, the clip holds {AudioWatermark.Capacity(mono.Length)} bits.");
            return;
        }

        var marked = AudioWatermark.Embed(mono, bits, strength, key);
        markedInterleaved = AudioUtility.ApplyMonoDifference(interleaved, channels, mono, marked);

        var difference = new float[mono.Length];
        for (var i = 0; i < mono.Length; i++)
            difference[i] = marked[i] - mono[i];

        var recovered = AudioWatermark.Extract(marked, bits.Length, strength, key);
        var bitErrorRate = AudioWatermark.BitErrorRate(bits, recovered);

        watermarkedClip = CreateClip("Watermarked", markedInterleaved, channels, sampleRate);
        differenceClip = CreateClip("Difference", difference, 1, sampleRate);

        root.Q<Waveform>("original-wave").SetSamples(mono);
        root.Q<Label>("source-info").text = $"{source.length:F1}s · {sampleRate}Hz · {(channels == 1 ? "mono" : $"{channels}ch")}";
        root.Q<Waveform>("watermarked-wave").SetSamples(marked);
        root.Q<Waveform>("difference-wave").SetSamples(difference);
        root.Q<Waveform>("crop-wave").SetSamples(marked);
        root.Q<Label>("difference-title").text = $"Difference · SNR {AudioUtility.SignalToNoiseRatio(mono, marked):F1} dB";

        ShowPayload("embed", recovered);
        ShowResult("embed", bitErrorRate, ("Payload", $"{bits.Length} bits × {repetitions}"));
        UpdateCropView();

        isAttackStale = true;
        isCropStale = true;
        if (page == Page.Attack)
            StartAttacks();
        if (page == Page.Crop)
            RunCrop();
    }

    private void StartAttacks()
    {
        if (attackRoutine != null)
            StopCoroutine(attackRoutine);
        attackRoutine = StartCoroutine(RunAttacks());
    }

    /// <summary>
    /// External encodes and all extractions run on the thread pool. Unity imports run one per frame on the main thread.
    /// Each cell is filled in as soon as its task finishes.
    /// </summary>
    private IEnumerator RunAttacks()
    {
        isAttackStale = false;

        foreach (var cell in attackCells)
        {
            cell.Clip = null;
            cell.Text.text = "";
            cell.Image.image = null;
            SetResult(cell.Result, "…", null);
        }

        if (markedInterleaved == null) yield break;

        // Captured so tasks keep working on this run's data even if a new run starts
        var input = markedInterleaved;
        var expected = bits;
        var inputChannels = channels;
        var inputRate = sampleRate;
        var watermarkKey = key;
        var watermarkStrength = strength;

        AttackResult Extract(float[] attacked, int rate)
        {
            var mono = AudioUtility.Resample(AudioUtility.ToMono(attacked, inputChannels), rate, inputRate);
            var recovered = AudioWatermark.Extract(mono, expected.Length, watermarkStrength, watermarkKey);
            return new AttackResult
            {
                Attacked = attacked,
                Rate = rate,
                Recovered = recovered,
                BitErrorRate = AudioWatermark.BitErrorRate(expected, recovered),
            };
        }

        var jobs = new List<(AttackCell cell, Task<AttackResult> task)>();

        foreach (var cell in attackCells)
        {
            if (AudioAttack.RequiresMainThread(cell.Attack)) continue;
            jobs.Add((cell, Task.Run(() =>
            {
                var attacked = AudioAttack.Apply(cell.Attack, cell.Level, input, inputChannels, inputRate, out var rate);
                return Extract(attacked, rate);
            })));
        }

        foreach (var cell in attackCells)
        {
            if (!AudioAttack.RequiresMainThread(cell.Attack)) continue;
            yield return null;
            ShowFinishedAttacks(jobs);

            try
            {
                var attacked = AudioAttack.Apply(cell.Attack, cell.Level, input, inputChannels, inputRate, out var rate);
                jobs.Add((cell, Task.Run(() => Extract(attacked, rate))));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                SetResult(cell.Result, "failed", false);
            }
        }

        while (jobs.Count > 0)
        {
            yield return null;
            ShowFinishedAttacks(jobs);
        }

        attackRoutine = null;
    }

    private void ShowFinishedAttacks(List<(AttackCell cell, Task<AttackResult> task)> jobs)
    {
        for (var i = jobs.Count - 1; i >= 0; i--)
        {
            var (cell, task) = jobs[i];
            if (!task.IsCompleted) continue;
            jobs.RemoveAt(i);

            if (task.IsFaulted)
            {
                Debug.LogException(task.Exception);
                SetResult(cell.Result, "failed", false);
                continue;
            }

            var result = task.Result;
            cell.Clip = CreateClip($"{cell.Attack} {cell.Level}", result.Attacked, channels, result.Rate);
            SetResult(cell.Result, $"BER {result.BitErrorRate:P1}", result.BitErrorRate == 0);

            if (payloadType == PayloadType.Text)
            {
                var text = Payload.ToText(result.Recovered);
                cell.Text.text = text;
                cell.Text.EnableInClassList("payload-text--match", text == message);
                cell.Text.EnableInClassList("payload-text--mismatch", text != message);
            }
            else
            {
                cell.Image.image = CreateTexture(result.Recovered);
            }
        }
    }

    private void UpdateCropView()
    {
        root.Q("crop-shade-start").style.width = Length.Percent(cropRange.x * 100);
        root.Q("crop-shade-end").style.width = Length.Percent((1 - cropRange.y) * 100);

        if (markedInterleaved == null) return;
        var duration = (float)markedInterleaved.Length / channels / sampleRate;
        root.Q<Label>("crop-title").text = $"KEEP {cropRange.x * duration:F2}s – {cropRange.y * duration:F2}s";
    }

    private void RunCrop()
    {
        isCropStale = false;
        if (markedInterleaved == null) return;
        if (playingButton == root.Q<Button>("play-crop"))
            StopPlayback();

        var frameCount = markedInterleaved.Length / channels;
        var start = (int)(cropRange.x * frameCount);
        var end = (int)(cropRange.y * frameCount);
        var cropped = markedInterleaved[(start * channels)..(end * channels)];
        var croppedMono = AudioUtility.ToMono(cropped, channels);

        if (croppedMono.Length < AudioWatermark.SamplesPerBit * 2)
        {
            cropClip = null;
            ShowError("crop", "The kept part is too short.");
            return;
        }

        var recovered = AudioWatermark.Extract(croppedMono, bits.Length, strength, key);
        var bitErrorRate = AudioWatermark.BitErrorRate(bits, recovered);
        cropClip = CreateClip("Cropped", cropped, channels, sampleRate);

        ShowPayload("crop", recovered);
        ShowResult("crop", bitErrorRate,
            ("Kept", $"{(float)(end - start) / sampleRate:F2}s"),
            ("Cut at sample", $"{start:N0}"),
            ("…mod 64", $"{start % AudioWatermark.SamplesPerBit}"),
            ("Repetitions", $"{AudioWatermark.Repetitions(croppedMono.Length, bits.Length)}"));
    }

    private bool[] CreateBits()
    {
        if (payloadType == PayloadType.Text)
            return Payload.FromText(message);

        var pixels = watermark.GetPixels();
        var result = new bool[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
            result[i] = pixels[i].r > 0.5f;
        return result;
    }

    private Texture2D CreateTexture(bool[] pixelBits)
    {
        var pixels = new Color[pixelBits.Length];
        for (var i = 0; i < pixelBits.Length; i++)
            pixels[i] = pixelBits[i] ? Color.white : Color.black;

        var texture = new Texture2D(watermark.width, watermark.height) { filterMode = FilterMode.Point };
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private void ShowPayload(string prefix, bool[] recovered)
    {
        if (payloadType == PayloadType.Text)
        {
            var recoveredText = Payload.ToText(recovered);
            var after = root.Q<Label>($"{prefix}-text-after");
            root.Q<Label>($"{prefix}-text-before").text = message;
            after.text = recoveredText;
            after.EnableInClassList("payload-text--match", recoveredText == message);
            after.EnableInClassList("payload-text--mismatch", recoveredText != message);
            return;
        }

        root.Q<Image>($"{prefix}-image-before").image = watermark;
        root.Q<Image>($"{prefix}-image-after").image = CreateTexture(recovered);
    }

    private void ShowResult(string prefix, float bitErrorRate, params (string label, string value)[] rows)
    {
        SetResult(root.Q<Label>($"{prefix}-ber"), $"{bitErrorRate:P1}", bitErrorRate == 0);

        var stats = root.Q($"{prefix}-stats");
        stats.Clear();
        foreach (var (label, value) in rows)
        {
            var row = CreateElement("stat");
            row.Add(CreateLabel(label, "stat__label"));
            row.Add(CreateLabel(value, "stat__value"));
            stats.Add(row);
        }

        root.Q<Label>($"{prefix}-status").text = "";
    }

    private void ShowError(string prefix, string error)
    {
        SetResult(root.Q<Label>($"{prefix}-ber"), "—", null);
        root.Q($"{prefix}-stats").Clear();
        root.Q<Label>($"{prefix}-status").text = error;
    }

    private static void SetResult(Label label, string text, bool? isOk)
    {
        label.text = text;
        label.EnableInClassList("ber--ok", isOk == true);
        label.EnableInClassList("ber--ng", isOk == false);
    }

    private static Label CreateLabel(string text, string className)
    {
        var label = new Label(text);
        label.AddToClassList(className);
        return label;
    }

    private static VisualElement CreateElement(params string[] classNames)
    {
        var element = new VisualElement();
        foreach (var className in classNames)
            element.AddToClassList(className);
        return element;
    }

    private static AudioClip CreateClip(string name, float[] interleaved, int channels, int sampleRate)
    {
        var clip = AudioClip.Create(name, interleaved.Length / channels, channels, sampleRate, false);
        clip.SetData(interleaved, 0);
        return clip;
    }
}
