using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using ZoneGuard.Core.Models;

namespace ZoneGuard.Api.Vision;

public sealed class Yolo26Detector : IDisposable
{
    private const int InputSize = 640;

    private static readonly Dictionary<int, string> TargetClasses = new()
    {
        [0] = "person",
        [1] = "bicycle",
        [2] = "car",
        [3] = "motorcycle",
        [5] = "bus",
        [7] = "truck"
    };

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly float _confidenceThreshold;
    private readonly byte[] _rgbBuffer = new byte[InputSize * InputSize * 3];
    private readonly float[] _tensorBuffer = new float[3 * InputSize * InputSize];

    public Yolo26Detector(string modelPath, float confidenceThreshold = 0.40f)
    {
        if (!File.Exists(modelPath))
            throw new FileNotFoundException($"ONNX model not found at '{modelPath}'.", modelPath);

        _confidenceThreshold = confidenceThreshold;

        var options = new Microsoft.ML.OnnxRuntime.SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };

        _session = new InferenceSession(modelPath, options);
        _inputName = _session.InputMetadata.Keys.First();
    }

    public IReadOnlyList<Detection> Detect(Mat bgrFrame)
    {
        if (bgrFrame.Empty())
            return [];

        int origW = bgrFrame.Width;
        int origH = bgrFrame.Height;

        // 1. Letterbox resize to 640x640 while preserving aspect ratio
        float scale = MathF.Min((float)InputSize / origW, (float)InputSize / origH);
        int newW = (int)MathF.Round(origW * scale);
        int newH = (int)MathF.Round(origH * scale);

        int padLeft = (InputSize - newW) / 2;
        int padRight = InputSize - newW - padLeft;
        int padTop = (InputSize - newH) / 2;
        int padBottom = InputSize - newH - padTop;

        using var resized = new Mat();
        Cv2.Resize(bgrFrame, resized, new Size(newW, newH), 0, 0, InterpolationFlags.Linear);

        using var padded = new Mat();
        Cv2.CopyMakeBorder(
            resized, padded,
            padTop, padBottom, padLeft, padRight,
            BorderTypes.Constant,
            new Scalar(114, 114, 114));

        using var rgb = new Mat();
        Cv2.CvtColor(padded, rgb, ColorConversionCodes.BGR2RGB);

        // 2. Pack into NCHW float32 tensor normalized to [0, 1]
        Marshal.Copy(rgb.Data, _rgbBuffer, 0, _rgbBuffer.Length);

        const int planeSize = InputSize * InputSize;
        for (int i = 0; i < planeSize; i++)
        {
            int src = i * 3;
            _tensorBuffer[i] = _rgbBuffer[src] * (1f / 255f);
            _tensorBuffer[planeSize + i] = _rgbBuffer[src + 1] * (1f / 255f);
            _tensorBuffer[planeSize * 2 + i] = _rgbBuffer[src + 2] * (1f / 255f);
        }

        var inputTensor = new DenseTensor<float>(_tensorBuffer, [1, 3, InputSize, InputSize]);
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(_inputName, inputTensor)
        };

        // 3. Run ONNX Runtime inference (YOLO26 NMS-free output: [1, N, 6])
        using var results = _session.Run(inputs);
        var output = results[0].AsTensor<float>();

        if (output.Dimensions.Length != 3 || output.Dimensions[2] != 6)
        {
            throw new InvalidOperationException(
                $"Unexpected ONNX output shape [{string.Join(", ", output.Dimensions.ToArray())}]. " +
                "Expected [1, N, 6] from YOLO26 exported with nms=False.");
        }

        int numDetections = output.Dimensions[1];
        var detections = new List<Detection>();

        for (int i = 0; i < numDetections; i++)
        {
            float score = output[0, i, 4];
            if (score < _confidenceThreshold)
                continue;

            int classId = (int)MathF.Round(output[0, i, 5]);
            if (!TargetClasses.TryGetValue(classId, out string? label))
                continue;

            // Undo letterbox offset and scale back to original frame coordinates
            float x1 = Math.Clamp((output[0, i, 0] - padLeft) / scale, 0f, origW);
            float y1 = Math.Clamp((output[0, i, 1] - padTop) / scale, 0f, origH);
            float x2 = Math.Clamp((output[0, i, 2] - padLeft) / scale, 0f, origW);
            float y2 = Math.Clamp((output[0, i, 3] - padTop) / scale, 0f, origH);

            if (x2 <= x1 || y2 <= y1)
                continue;

            detections.Add(new Detection(new BoundingBox(x1, y1, x2, y2), score, classId, label));
        }

        return detections;
    }

    public void Dispose() => _session.Dispose();
}