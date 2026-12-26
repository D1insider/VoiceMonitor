using System.Runtime.InteropServices;

namespace VoiceMonitor;

internal sealed class MonitorSession : IDisposable
{
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEvent stop = new(false);
    private float gain;
    private float peak;
    private bool suppressNoise;
    private bool speechOnly;

    public MonitorSession(string inputId, string outputId, int bufferMs, float gain, bool suppressNoise, bool speechOnly)
    {
        this.gain = gain;
        this.suppressNoise = suppressNoise;
        this.speechOnly = speechOnly;
        Completion = Task.Factory.StartNew(() => Run(inputId, outputId, bufferMs),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public Task Ready => ready.Task;
    public Task Completion { get; }
    public float Peak => Volatile.Read(ref peak);
    public void SetGain(float value) => Volatile.Write(ref gain, value);
    public void SetNoiseSuppression(bool enabled) => Volatile.Write(ref suppressNoise, enabled);
    public void SetSpeechOnly(bool enabled) => Volatile.Write(ref speechOnly, enabled);
    public void Stop() => stop.Set();
    public void Dispose() => stop.Dispose();

    private void Run(string inputId, string outputId, int bufferMs)
    {
        using AutoResetEvent captured = new(false);
        using AutoResetEvent rendered = new(false);
        IDeviceEnumerator? enumerator = null;
        IDevice? input = null;
        IDevice? output = null;
        IAudioClient? capture = null;
        IAudioClient? render = null;
        ICaptureClient? reader = null;
        IRenderClient? writer = null;
        IntPtr audioPriority = IntPtr.Zero;

        try
        {
            uint taskIndex = 0;
            audioPriority = AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);
            enumerator = CoreAudio.CreateEnumerator();
            input = CoreAudio.OpenDevice(enumerator, AudioFlow.Capture, inputId);
            output = CoreAudio.OpenDevice(enumerator, AudioFlow.Render, outputId);
            capture = CoreAudio.OpenClient(input, 1);
            render = CoreAudio.OpenClient(output, 2);
            capture.SetEventHandle(captured.SafeWaitHandle.DangerousGetHandle());
            render.SetEventHandle(rendered.SafeWaitHandle.DangerousGetHandle());
            reader = CoreAudio.GetService<ICaptureClient>(capture);
            writer = CoreAudio.GetService<IRenderClient>(render);

            render.GetBufferSize(out uint capacity);
            render.GetDevicePeriod(out long period, out _);
            bool lowLatency = bufferMs == 12;
            int minimumFrames = (int)Math.Ceiling(period * 48000 / 10_000_000.0) + (lowLatency ? 48 : 240);
            int target = Math.Min((int)capacity, Math.Max(bufferMs * 48, minimumFrames));
            int reserve = lowLatency ? 96 : 480;
            int burstAllowance = lowLatency ? 480 : 1440;
            SampleBuffer samples = new(Math.Max(4800, target * 2));
            NoiseSuppressor suppressor = new();
            SpeechGate speechGate = new();
            bool gateEnabled = false;
            WaitHandle[] handles = [stop, rendered, captured];
            uint initialFrames = (uint)target;
            writer.GetBuffer(initialFrames, out _);
            writer.ReleaseBuffer(initialFrames, 2);
            capture.Start();
            render.Start();
            ready.TrySetResult();

            while (WaitHandle.WaitAny(handles) != 0)
            {
                ReadCapture(reader, samples, suppressor, speechGate, ref gateEnabled);
                FillOutput(render, writer, samples, target, reserve, burstAllowance);
            }
        }
        catch (Exception ex)
        {
            ready.TrySetException(ex);
            throw;
        }
        finally
        {
            StopClient(render);
            StopClient(capture);
            CoreAudio.Release(writer);
            CoreAudio.Release(reader);
            CoreAudio.Release(render);
            CoreAudio.Release(capture);
            CoreAudio.Release(output);
            CoreAudio.Release(input);
            CoreAudio.Release(enumerator);
            if (audioPriority != IntPtr.Zero)
                AvRevertMmThreadCharacteristics(audioPriority);
        }
    }

    private unsafe void ReadCapture(ICaptureClient reader, SampleBuffer samples, NoiseSuppressor suppressor,
        SpeechGate speechGate, ref bool gateEnabled)
    {
        float packetPeak = 0;
        bool captured = false;
        while (true)
        {
            reader.GetNextPacketSize(out uint pending);
            if (pending == 0)
                break;

            reader.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
            try
            {
                var input = (float*)data;
                bool silent = (flags & 2) != 0 || data == IntPtr.Zero;
                bool enabled = Volatile.Read(ref suppressNoise);
                bool detectSpeech = Volatile.Read(ref speechOnly);
                if ((flags & 1) != 0)
                {
                    suppressor.Reset();
                    speechGate.ResetAnalysis();
                }
                if (detectSpeech != gateEnabled)
                {
                    speechGate.Reset();
                    packetPeak = 0;
                    Volatile.Write(ref peak, 0);
                    gateEnabled = detectSpeech;
                }

                for (int i = 0; i < frames; i++)
                {
                    float sample = silent ? 0 : input[i];
                    float output = suppressor.Process(sample, enabled);
                    if (gateEnabled)
                        output *= speechGate.GainFor(sample);
                    packetPeak = Math.Max(packetPeak, Math.Abs(gateEnabled ? output : sample));
                    samples.Push(output);
                }
                captured = true;
            }
            finally
            {
                reader.ReleaseBuffer(frames);
            }
        }

        if (captured)
            Volatile.Write(ref peak, gateEnabled && speechGate.IsMuted ? 0 : Math.Max(packetPeak, peak * 0.94f));
    }

    private unsafe void FillOutput(IAudioClient render, IRenderClient writer, SampleBuffer samples,
        int target, int reserve, int burstAllowance)
    {
        render.GetCurrentPadding(out uint padding);
        int frames = target - (int)padding;
        if (frames <= 0)
            return;

        float volume = Volatile.Read(ref gain);
        // The capture and playback devices can have slightly different clocks.
        // Keep a small reserve and correct the playback rate without changing either device.
        samples.TrimTo(frames + reserve + burstAllowance);
        double step = 1 + Math.Clamp((samples.Count - frames - reserve) * 0.00001, -0.012, 0.012);
        // Capture and render events can arrive out of phase. Let the next capture
        // event fill any remaining space instead of queuing silence ahead of it.
        frames = Math.Min(frames, samples.FramesAvailable(step));
        if (frames == 0)
            return;

        writer.GetBuffer((uint)frames, out IntPtr data);
        try
        {
            var output = (float*)data;
            for (int i = 0; i < frames; i++)
            {
                float sample = Math.Clamp(samples.Read(step) * volume, -1, 1);
                output[2 * i] = sample;
                output[2 * i + 1] = sample;
            }
        }
        finally
        {
            writer.ReleaseBuffer((uint)frames, 0);
        }
    }

    private static void StopClient(IAudioClient? client)
    {
        try
        {
            client?.Stop();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // A disconnected endpoint can no longer be stopped.
        }
    }

    [DllImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", CharSet = CharSet.Unicode)]
    private static extern IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);

    [DllImport("avrt.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);

    private sealed class SampleBuffer(int capacity)
    {
        private readonly float[] samples = new float[capacity];
        private int head;
        private double phase;
        public int Count { get; private set; }

        public int FramesAvailable(double step) => Math.Max(0, (int)Math.Ceiling((Count - phase) / step));

        public void Push(float value)
        {
            TrimTo(samples.Length - 1);
            samples[(head + Count) % samples.Length] = value;
            Count++;
        }

        public void TrimTo(int count)
        {
            if (Count > count)
            {
                head = (head + Count - count) % samples.Length;
                Count = count;
                phase = 0;
            }
        }

        public float Read(double step)
        {
            if (Count == 0)
                return 0;

            float first = samples[head];
            float next = Count > 1 ? samples[(head + 1) % samples.Length] : first;
            float interpolated = first + (next - first) * (float)phase;
            phase += step;
            int consumed = Math.Min((int)phase, Count);
            phase = Count == consumed ? 0 : phase - consumed;
            head = (head + consumed) % samples.Length;
            Count -= consumed;
            return interpolated;
        }
    }
}
