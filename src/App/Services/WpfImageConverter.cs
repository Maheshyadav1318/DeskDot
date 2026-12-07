using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using DeskDot.Core.Modules;

namespace DeskDot.App.Services;

public sealed class WpfImageConverter : IImageConverter
{
    public Task<string> ConvertAsync(
        string sourceFilePath,
        ShelvedImageFormat targetFormat,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(sourceFilePath))
            {
                throw new FileNotFoundException("Source image file was not found.", sourceFilePath);
            }

            string outputPath = FileShelfModule.BuildUniqueOutputPath(sourceFilePath, targetFormat);

            BitmapFrame frame;
            using (FileStream input = new(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(
                    input,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);

                if (decoder.Frames.Count == 0)
                {
                    throw new InvalidOperationException("No image frames were found in the selected file.");
                }

                frame = BitmapFrame.Create(decoder.Frames[0]);
            }

            cancellationToken.ThrowIfCancellationRequested();

            BitmapEncoder encoder = targetFormat switch
            {
                ShelvedImageFormat.Jpeg => new JpegBitmapEncoder { QualityLevel = 92 },
                ShelvedImageFormat.Bmp => new BmpBitmapEncoder(),
                ShelvedImageFormat.Gif => new GifBitmapEncoder(),
                ShelvedImageFormat.Tiff => new TiffBitmapEncoder(),
                _ => new PngBitmapEncoder(),
            };

            encoder.Frames.Add(frame);

            using (FileStream output = new(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                encoder.Save(output);
            }

            return outputPath;
        }, cancellationToken);
    }
}
