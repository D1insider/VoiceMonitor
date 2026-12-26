namespace VoiceMonitor;

// Causal processing at 48 kHz. Each output sample uses only the current and previous samples.
internal sealed class NoiseSuppressor
{
    private static readonly float Rumble = FilterRate(85);
    private static readonly float VoiceBand = FilterRate(1250);
    private static readonly float VoiceAttack = EnvelopeRate(3);
    private static readonly float VoiceRelease = EnvelopeRate(28);
    private static readonly float ClickAttack = EnvelopeRate(0.25f);
    private static readonly float ClickRelease = EnvelopeRate(4);
    private static readonly float TrebleAverage = EnvelopeRate(32);
    private static readonly float GateOpen = EnvelopeRate(3);
    private static readonly float GateClose = EnvelopeRate(46);
    private static readonly float TrebleRecover = EnvelopeRate(14);

    private float lowFrequency;
    private float speechBand;
    private float speechLevel;
    private float treblePeak;
    private float trebleLevel;
    private float gateGain = 0.075f;
    private float trebleGain = 0.72f;
    private float wet;

    public float Process(float input, bool enabled)
    {
        if (!enabled && wet == 0)
            return input;

        wet = Math.Clamp(wet + (enabled ? 1f : -1f) / 240, 0, 1);
        if (wet == 0)
        {
            Reset();
            return input;
        }

        lowFrequency += Rumble * (input - lowFrequency);
        float filtered = input - lowFrequency;
        speechBand += VoiceBand * (filtered - speechBand);
        float treble = filtered - speechBand;
        float voiceMagnitude = Math.Abs(speechBand);
        float trebleMagnitude = Math.Abs(treble);

        speechLevel = Follow(speechLevel, voiceMagnitude, VoiceAttack, VoiceRelease);
        treblePeak = Follow(treblePeak, trebleMagnitude, ClickAttack, ClickRelease);
        trebleLevel += TrebleAverage * (trebleMagnitude - trebleLevel);

        // Short, treble-heavy transients contribute little to the estimate of speech.
        float transient = Math.Max(0, treblePeak - 2.4f * trebleLevel);
        float voice = Math.Max(0, speechLevel - 0.34f * transient);
        float openness = Math.Clamp((voice - 0.0014f) / 0.0061f, 0, 1);
        float targetGate = 0.075f + 0.925f * openness * openness;
        gateGain = Follow(gateGain, targetGate, GateOpen, GateClose);

        // During speech, attenuate the treble of a click while retaining the main voice band.
        float clickStrength = Math.Clamp((transient - 0.45f * speechLevel - 0.003f) / 0.028f, 0, 1);
        float targetTreble = 0.72f - 0.51f * clickStrength;
        trebleGain = Follow(trebleGain, targetTreble, TrebleRecover, ClickAttack);

        float processed = (speechBand + treble * trebleGain) * gateGain;
        return input + wet * (processed - input);
    }

    public void Reset()
    {
        lowFrequency = speechBand = speechLevel = treblePeak = trebleLevel = wet = 0;
        gateGain = 0.075f;
        trebleGain = 0.72f;
    }

    private static float Follow(float current, float target, float rising, float falling) =>
        current + (target - current) * (target > current ? rising : falling);

    private static float FilterRate(float frequency) =>
        1 - MathF.Exp(-2 * MathF.PI * frequency / 48000);

    private static float EnvelopeRate(float milliseconds) =>
        1 - MathF.Exp(-1 / (48 * milliseconds));
}
