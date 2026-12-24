using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using System.Diagnostics;

namespace NeoOrder.OneGate.Controls.Views;

internal sealed partial class ChatStickerAnimationView : SKCanvasView
{
    SKBitmap? currentFrame;
    TaskCompletionSource? firstPaint;
    CancellationToken playback;

    public async Task PlayAsync(string file, Action onFirstFrame, CancellationToken cancellation)
    {
        playback = cancellation;
        try
        {
            using var asset = await FileSystem.OpenAppPackageFileAsync(file);
            using var buffer = new MemoryStream();
            await asset.CopyToAsync(buffer, cancellation);
            buffer.Position = 0;
            using var codec = SKCodec.Create(buffer) ?? throw new InvalidDataException("Invalid sticker animation.");
            var frames = codec.FrameInfo;
            if (codec.EncodedFormat != SKEncodedImageFormat.Webp || codec.Info.Width != 384 || codec.Info.Height != 384
                || frames.Length < 2 || frames.Any(frame => frame.Duration <= 0))
                throw new InvalidDataException("Unexpected sticker animation dimensions or frame timing.");
            int duration = frames.Sum(frame => frame.Duration);

            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var first = new SKBitmap(info);
            using var second = new SKBitmap(info);
            await Task.Run(() => DecodeFrame(codec, frames[0], 0, first, second), cancellation);
            cancellation.ThrowIfCancellationRequested();
            var paintSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            firstPaint = paintSignal;
            currentFrame = first;
            IsVisible = true;
            InvalidateSurface();
            await paintSignal.Task.WaitAsync(cancellation);
            cancellation.ThrowIfCancellationRequested();
            firstPaint = null;
            onFirstFrame();
            cancellation.ThrowIfCancellationRequested();

            var clock = Stopwatch.StartNew();
            var front = first;
            var back = second;
            int nextFrameAt = frames[0].Duration;
            for (int index = 1; index < frames.Length; index++)
            {
                await Task.Run(() => DecodeFrame(codec, frames[index], index, back, front), cancellation);
                await DelayUntilAsync(clock, nextFrameAt, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (clock.ElapsedMilliseconds >= duration) break;
                (front, back) = (back, front);
                currentFrame = front;
                InvalidateSurface();
                nextFrameAt += frames[index].Duration;
            }
            await DelayUntilAsync(clock, duration, cancellation);
        }
        finally
        {
            if (playback == cancellation) ResetFrame();
        }
    }

    public void ResetFrame()
    {
        currentFrame = null;
        firstPaint = null;
        IsVisible = false;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (currentFrame is { } frame)
        {
            float side = Math.Min(e.Info.Width, e.Info.Height);
            float x = (e.Info.Width - side) / 2;
            float y = (e.Info.Height - side) / 2;
            canvas.DrawBitmap(frame, new SKRect(x, y, x + side, y + side), new SKSamplingOptions(SKFilterMode.Nearest));
            firstPaint?.TrySetResult();
        }
        base.OnPaintSurface(e);
    }

    static Task DelayUntilAsync(Stopwatch clock, int deadline, CancellationToken cancellation) =>
        Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, deadline - clock.ElapsedMilliseconds)), cancellation);

    static unsafe void DecodeFrame(SKCodec codec, SKCodecFrameInfo frame, int index, SKBitmap target, SKBitmap previous)
    {
        int priorFrame = -1;
        if (frame.RequiredFrame >= 0)
        {
            // WebP may encode only the updated rectangle of this frame.
            var source = new ReadOnlySpan<byte>((void*)previous.GetPixels(), previous.ByteCount);
            source.CopyTo(new Span<byte>((void*)target.GetPixels(), target.ByteCount));
            priorFrame = index - 1;
        }
        else target.Erase(SKColors.Transparent);
        if (codec.GetPixels(target.Info, target.GetPixels(), target.RowBytes, new SKCodecOptions(index, priorFrame))
            != SKCodecResult.Success)
            throw new InvalidDataException($"Sticker animation frame {index} could not be decoded.");
    }
}
