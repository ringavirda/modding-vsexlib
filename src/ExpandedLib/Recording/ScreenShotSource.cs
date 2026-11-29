using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SkiaSharp;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace ExpandedLib.Recording;

/// <summary>Takes the game's screenshots: grabs the frame on the render thread the frame after a request, then
/// scales and encodes it on a task.</summary>
internal sealed class ScreenShotSource : IShotSource, IRenderer {
  private readonly ICoreClientAPI capi;
  private readonly List<(long Frame, Action<byte[]?, string?> Done)> pending =
  [];
  private long frame;

  public ScreenShotSource(ICoreClientAPI capi) {
    this.capi = capi;
    capi.Event.RegisterRenderer(
      this,
      EnumRenderStage.AfterFinalComposition,
      "exlib-recorder-shot"
    );
  }

  public double RenderOrder => 1;

  public int RenderRange => 1;

  public void Request(Action<byte[]?, string?> completed) {
    lock (pending)
      pending.Add((frame, completed));
  }

  public void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
    List<Action<byte[]?, string?>> due;
    lock (pending) {
      frame++;
      due = [.. pending.Where(p => p.Frame < frame).Select(p => p.Done)];
      pending.RemoveAll(p => p.Frame < frame);
    }
    foreach (Action<byte[]?, string?> done in due)
      Grab(done);
  }

  private void Grab(Action<byte[]?, string?> done) {
    BitmapRef bmp;
    SKBitmap source;
    try {
      bmp = capi.Render.GrabScreenshot(
        capi.Render.FrameWidth,
        capi.Render.FrameHeight,
        false,
        true,
        false
      );
      source = (bmp as BitmapExternal)?.bmp ?? FromPixels(bmp);
    } catch (Exception e) {
      done(null, e.Message);
      return;
    }
    Task.Run(() => {
      try {
        done(Encode(source), null);
      } catch (Exception e) {
        done(null, e.Message);
      } finally {
        bmp.Dispose();
        source.Dispose();
      }
    });
  }

  private static SKBitmap FromPixels(BitmapRef bmp) {
    var bitmap = new SKBitmap(bmp.Width, bmp.Height);
    bitmap.Pixels = Array.ConvertAll(bmp.Pixels, p => new SKColor((uint)p));
    return bitmap;
  }

  private static byte[] Encode(SKBitmap source) {
    (int width, int height) = ShotScaler.Size(source.Width, source.Height);
    SKBitmap shown = source;
    if (width != source.Width) {
      shown = new SKBitmap(width, height);
      using var canvas = new SKCanvas(shown);
      canvas.DrawBitmap(source, new SKRect(0, 0, width, height));
    }
    try {
      using SKImage image = SKImage.FromBitmap(shown);
      using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
      return data.ToArray();
    } finally {
      if (!ReferenceEquals(shown, source))
        shown.Dispose();
    }
  }

  public void Dispose() {
    capi.Event.UnregisterRenderer(this, EnumRenderStage.AfterFinalComposition);
    lock (pending)
      pending.Clear();
  }
}
