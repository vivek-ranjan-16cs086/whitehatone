using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using System.Runtime.InteropServices;

namespace Whitehatone.Endpoints;

public sealed class PassiveLiveness(string modelPath) : IDisposable
{
    static PassiveLiveness()
    {
        if (!OperatingSystem.IsWindows()) return;
        NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, (name, assembly, flags) =>
        {
            if (name != "onnxruntime" && name != "onnxruntime.dll") return IntPtr.Zero;
            var path = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "onnxruntime.dll");
            if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "onnxruntime.dll");
            return NativeLibrary.Load(path);
        });
    }

    private readonly InferenceSession model = new(modelPath);

    public double Score(Mat image, Rect2d face)
    {
        if (!(face.Width > 0 && face.Height > 0) || image.Empty())
            throw new AttendanceError("Invalid face region.");
        var scale = Math.Min(2.7, Math.Min(image.Width / face.Width, image.Height / face.Height));
        int width = Math.Clamp((int)(face.Width * scale), 1, image.Width);
        int height = Math.Clamp((int)(face.Height * scale), 1, image.Height);
        int x = Math.Clamp((int)(face.X + (face.Width - width) / 2), 0, image.Width - width);
        int y = Math.Clamp((int)(face.Y + (face.Height - height) / 2), 0, image.Height - height);
        using var crop = new Mat(image, new Rect(x, y, width, height));
        using var blob = CvDnn.BlobFromImage(crop, 1, new Size(80, 80));
        var pixels = new float[3 * 80 * 80];
        System.Runtime.InteropServices.Marshal.Copy(blob.Data, pixels, 0, pixels.Length);
        try
        {
            var input = NamedOnnxValue.CreateFromTensor(model.InputNames.Single(),
                new DenseTensor<float>(pixels, new[] { 1, 3, 80, 80 }));
            using var output = model.Run(new[] { input });
            var logits = output.Single().AsTensor<float>().ToArray();
            if (logits.Length != 3 || logits.Any(value => !float.IsFinite(value)))
                throw new AttendanceError("Invalid liveness model result.");
            var max = logits.Max();
            return Math.Exp(logits[1] - max) / logits.Sum(value => Math.Exp(value - max));
        }
        finally { Array.Clear(pixels); }
    }

    public void Dispose() => model.Dispose();
}
