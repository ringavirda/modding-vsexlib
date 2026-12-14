#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using SkiaSharp;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace ExpandedLib.Recording;

/// <summary>Takes the game's screenshots the way the game's own screenshot key does with the scale option off:
/// at the end of the frame (<see cref="EnumRenderStage.Done"/>), from the default framebuffer at window size,
/// the frame after a request. The grab runs on the render thread; scaling and encoding run on a task.</summary>
internal sealed class ScreenShotSource : IShotSource, IRenderer
{
  private readonly ICoreClientAPI capi;
  private readonly List<(
    long Frame,
    Action<byte[]?, string?, double> Done
  )> pending = [];
  private long frame;

  public ScreenShotSource(ICoreClientAPI capi)
  {
    this.capi = capi;
    capi.Event.RegisterRenderer(
      this,
      EnumRenderStage.Done,
      "exlib-recorder-shot"
    );
  }

  public double RenderOrder => 1;

  public int RenderRange => 1;

  public void Request(Action<byte[]?, string?, double> completed)
  {
    lock (pending)
      pending.Add((frame, completed));
  }

  public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
  {
    List<Action<byte[]?, string?, double>> due;
    lock (pending)
    {
      frame++;
      due = [.. pending.Where(p => p.Frame < frame).Select(p => p.Done)];
      pending.RemoveAll(p => p.Frame < frame);
    }
    foreach (Action<byte[]?, string?, double> done in due)
      Grab(done);
  }

  private void Grab(Action<byte[]?, string?, double> done)
  {
    BitmapRef? bmp = null;
    SKBitmap source;
    FrameBufferRef? before = capi.Render.CurrentFrameBuffer;
    try
    {
      capi.Render.CurrentFrameBuffer = null;
      bmp = capi.Render.GrabScreenshot(
        capi.Render.FrameWidth,
        capi.Render.FrameHeight,
        false,
        true,
        false
      );
      source = (bmp as BitmapExternal)?.bmp ?? FromPixels(bmp);
    }
    catch (Exception e)
    {
      bmp?.Dispose();
      done(null, e.Message, 0);
      return;
    }
    finally
    {
      capi.Render.CurrentFrameBuffer = before;
    }
    BitmapRef grabbed = bmp!;
    Task.Run(() =>
    {
      var timer = Stopwatch.StartNew();
      try
      {
        byte[] jpeg = Encode(source);
        done(jpeg, null, timer.Elapsed.TotalMilliseconds);
      }
      catch (Exception e)
      {
        done(null, e.Message, timer.Elapsed.TotalMilliseconds);
      }
      finally
      {
        grabbed.Dispose();
        source.Dispose();
      }
    });
  }

  private static SKBitmap FromPixels(BitmapRef bmp)
  {
    var bitmap = new SKBitmap(bmp.Width, bmp.Height);
    try
    {
      bitmap.Pixels = Array.ConvertAll(bmp.Pixels, p => new SKColor((uint)p));
      return bitmap;
    }
    catch
    {
      bitmap.Dispose();
      throw;
    }
  }

  /// <summary>The picture as stored: JPEG at quality 85, scaled by <see cref="ShotScaler.Size"/>.</summary>
  internal static byte[] Encode(SKBitmap source)
  {
    (int width, int height) = ShotScaler.Size(source.Width, source.Height);
    SKBitmap shown = source;
    if (width != source.Width)
    {
      shown = new SKBitmap(width, height);
      using var canvas = new SKCanvas(shown);
      var target = new SKRect(0, 0, width, height);
#if GAME_GE_1_22
      using SKImage whole = SKImage.FromBitmap(source);
      canvas.DrawImage(
        whole,
        new SKRect(0, 0, source.Width, source.Height),
        target,
        new SKSamplingOptions(SKFilterMode.Linear),
        null
      );
#else
      using var paint = new SKPaint { FilterQuality = SKFilterQuality.Medium };
      canvas.DrawBitmap(source, target, paint);
#endif
    }
    try
    {
      using SKImage image = SKImage.FromBitmap(shown);
      using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
      return data.ToArray();
    }
    finally
    {
      if (!ReferenceEquals(shown, source))
        shown.Dispose();
    }
  }

  public void Dispose()
  {
    capi.Event.UnregisterRenderer(this, EnumRenderStage.Done);
    lock (pending)
      pending.Clear();
  }
}
#endif
