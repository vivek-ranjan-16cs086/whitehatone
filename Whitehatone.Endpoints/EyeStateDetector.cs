using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using System.Runtime.InteropServices;

namespace Whitehatone.Endpoints;

// OCEC (MIT): https://github.com/PINTO0309/OCEC
// The model returns the probability of an open eye from a cropped RGB eye image.
public sealed class EyeStateDetector(string modelPath) : IDisposable
{
    private readonly InferenceSession model = new(modelPath);

    public EyeState Observe(Mat image, Point2f first, Point2f second)
    {
        var horizontal = Math.Abs(second.X - first.X);
        var vertical = Math.Abs(second.Y - first.Y);
        if (horizontal < 23 || vertical > horizontal * .25) return EyeState.Unknown;

        var width = (int)Math.Round(horizontal * .52);
        var height = (int)Math.Round(width * .60);
        if (width < 12 || height < 7) return EyeState.Unknown;

        var left = ScoreCrop(image, first, width, height);
        var right = ScoreCrop(image, second, width, height);
        if (left >= .65 && right >= .65) return EyeState.Open;
        if (left <= .35 && right <= .35) return EyeState.Closed;
        return EyeState.Unknown;
    }

    private double? ScoreCrop(Mat image, Point2f center, int width, int height)
    {
        var x = (int)Math.Round(center.X - width / 2.0);
        var y = (int)Math.Round(center.Y - height / 2.0);
        if (x < 0 || y < 0 || x + width > image.Width || y + height > image.Height) return null;

        using var crop = new Mat(image, new Rect(x, y, width, height));
        return Score(crop);
    }

    public double Score(Mat eyeCrop)
    {
        var input = model.InputMetadata.Single();
        var dimensions = input.Value.Dimensions;
        if (dimensions.Length != 4 || dimensions[1] != 3 || dimensions[2] <= 0 || dimensions[3] <= 0)
            throw new AttendanceError("Invalid eye verification model.");
        var height = dimensions[2];
        var width = dimensions[3];
        using var blob = CvDnn.BlobFromImage(eyeCrop, 1.0 / 255, new Size(width, height), default, true, false);
        var pixels = new float[3 * height * width];
        Marshal.Copy(blob.Data, pixels, 0, pixels.Length);
        try
        {
            using var output = model.Run(new[] { NamedOnnxValue.CreateFromTensor(input.Key,
                new DenseTensor<float>(pixels, new[] { 1, 3, height, width })) });
            var probability = output.Single().AsTensor<float>().ToArray();
            if (probability.Length != 1 || !float.IsFinite(probability[0]) || probability[0] is < 0 or > 1)
                throw new AttendanceError("Invalid eye verification result.");
            return probability[0];
        }
        finally { Array.Clear(pixels); }
    }

    public void Dispose() => model.Dispose();
}
