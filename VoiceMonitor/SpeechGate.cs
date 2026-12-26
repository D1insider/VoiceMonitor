namespace VoiceMonitor;

// The detector looks at past samples, while the output gain applies to the current sample.
internal sealed class SpeechGate
{
    private enum Voicing { None, Quiet, Strong }

    private const int Decimation = 8;
    private const int AnalysisInterval = 30; // 5 ms at 6 kHz.
    private const int WindowLength = 72;
    private const int MinLag = 13;
    private const int MaxLag = 80;
    private const int HistoryMask = 255;
    private const int HoldSamples = 14400; // 300 ms, enough to bridge quiet syllables within a phrase.
    private const int MaxContinuationSamples = 20640;
    private const float FadeStep = 1f / 192;

    private readonly float[] history = new float[HistoryMask + 1];
    private int position;
    private int historyLength;
    private int untilDecimated = Decimation;
    private int untilAnalysis = AnalysisInterval;
    private int voicedFrames;
    private int hold;
    private int continuation;
    private float low;
    private float lowPass;
    private float filtered;
    private float gain;

    public bool IsMuted => hold == 0 && gain == 0;

    public float GainFor(float input)
    {
        low += 0.012f * (input - low);
        lowPass += 0.20f * (input - low - lowPass);
        filtered += 0.20f * (lowPass - filtered);
        if (--untilDecimated == 0)
        {
            untilDecimated = Decimation;
            history[position] = filtered;
            position = (position + 1) & HistoryMask;
            historyLength = Math.Min(2 * MaxLag, historyLength + 1);
            if (--untilAnalysis == 0)
            {
                untilAnalysis = AnalysisInterval;
                if (historyLength == 2 * MaxLag)
                    UpdateVoicing();
            }
        }

        if (hold > 0)
        {
            hold--;
            continuation = Math.Max(0, continuation - 1);
            gain = Math.Min(1, gain + FadeStep);
        }
        else
        {
            gain = Math.Max(0, gain - FadeStep);
        }

        return gain;
    }

    private void UpdateVoicing()
    {
        var voicing = DetectVoicing();
        voicedFrames = voicing == Voicing.Strong ? Math.Min(voicedFrames + 1, 2) : 0;
        if (voicedFrames == 2 || (voicing == Voicing.Strong && hold > 0))
        {
            hold = HoldSamples;
            continuation = MaxContinuationSamples;
        }
        else if (voicing == Voicing.Quiet && hold > 0)
        {
            // Quiet voicing can sustain an open gate briefly, but cannot open it.
            hold = Math.Max(hold, Math.Min(HoldSamples, continuation));
        }
    }

    private Voicing DetectVoicing()
    {
        int first = position - WindowLength;
        float currentEnergy = 0;
        for (int i = first; i < position; i++)
        {
            float value = history[i & HistoryMask];
            currentEnergy += value * value;
        }

        const float strongEnergy = WindowLength * 0.0028f * 0.0028f;
        const float quietEnergy = WindowLength * 0.0015f * 0.0015f;
        if (currentEnergy < (hold > 0 ? quietEnergy : strongEnergy))
            return Voicing.None;

        float minScore = hold > 0 ? 0.70f : 0.80f;
        float previousScore = 0;
        for (int lag = MinLag; lag <= MaxLag; lag++)
        {
            float correlation = 0;
            float previousEnergy = 0;
            for (int i = first; i < position; i++)
            {
                float current = history[i & HistoryMask];
                float previous = history[(i - lag) & HistoryMask];
                correlation += current * previous;
                previousEnergy += previous * previous;
            }

            float score = previousEnergy >= currentEnergy * 0.45f && currentEnergy >= previousEnergy * 0.45f
                ? correlation / MathF.Sqrt(currentEnergy * previousEnergy) : 0;
            if (previousScore >= minScore && score < previousScore)
                return ClassifyVoicing(lag - 1, previousScore, currentEnergy >= strongEnergy);
            previousScore = score;
        }

        return previousScore >= minScore
            ? ClassifyVoicing(MaxLag, previousScore, currentEnergy >= strongEnergy)
            : Voicing.None;
    }

    private Voicing ClassifyVoicing(int period, float score, bool strong)
    {
        // A repeating tone alone could be electrical hum or a fan. Look for voiced overtones.
        float fundamental = HarmonicEnergy(period, 1);
        float overtones = HarmonicEnergy(period, 2) + HarmonicEnergy(period, 3);
        if (strong && score >= 0.80f && overtones > Math.Max(fundamental * 0.0324f, period * period * 0.00000169f))
            return Voicing.Strong;
        return hold > 0 && overtones > Math.Max(fundamental * 0.0324f, period * period * 0.00000064f)
            ? Voicing.Quiet
            : Voicing.None;
    }

    private float HarmonicEnergy(int period, int harmonic)
    {
        float coefficient = 2 * MathF.Cos(2 * MathF.PI * harmonic / period);
        float previous = 0;
        float beforePrevious = 0;
        for (int i = position - 2 * period; i < position; i++)
        {
            float current = history[i & HistoryMask] + coefficient * previous - beforePrevious;
            beforePrevious = previous;
            previous = current;
        }

        return previous * previous + beforePrevious * beforePrevious - coefficient * previous * beforePrevious;
    }

    public void Reset()
    {
        ResetAnalysis();
        hold = continuation = 0;
        gain = 0;
    }

    public void ResetAnalysis()
    {
        position = historyLength = voicedFrames = 0;
        untilDecimated = Decimation;
        untilAnalysis = AnalysisInterval;
        low = lowPass = filtered = 0;
    }
}
