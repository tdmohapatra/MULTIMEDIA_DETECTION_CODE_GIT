using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Tesseract;
using ImageFormat = System.Drawing.Imaging.ImageFormat;
using STAR.AI.Ocr;
using STAR_MUTIMEDIA.Models;

namespace ImgToText.Services
{
    public class ImageTextService : IImageTextService, IDisposable
    {
        private readonly string _tessDataPath;
        private readonly TesseractEnginePool _pool;
        private readonly bool _ownsPool;
        private bool _disposed = false;

        public ImageTextService(string tessDataPath, TesseractEnginePool? pool = null)
        {
            _tessDataPath = tessDataPath ?? throw new ArgumentNullException(nameof(tessDataPath));

            // Validate tessdata directory exists
            if (!Directory.Exists(_tessDataPath))
            {
                throw new DirectoryNotFoundException($"Tessdata directory not found: {_tessDataPath}");
            }

            // Set environment variable for Tesseract
            Environment.SetEnvironmentVariable("TESSDATA_PREFIX", _tessDataPath);

            // Verify that required language files exist
            var engPath = Path.Combine(_tessDataPath, "eng.traineddata");
            if (!File.Exists(engPath))
            {
                System.Diagnostics.Debug.WriteLine($"Warning: Required language file not found at startup: {engPath}");
            }

            if (pool != null)
            {
                _pool = pool;
                _ownsPool = false;
            }
            else
            {
                _pool = new TesseractEnginePool(_tessDataPath, maxPerKey: 2);
                _ownsPool = true;
            }
        }

        public TextWithConfidence ExtractTextWithConfidence(string imagePath)
        {
            ValidateImagePath(imagePath);

            try
            {
                using var lease = _pool.Lease("eng", EngineMode.Default);
                using var img = Pix.LoadFromFile(imagePath);
                using var page = lease.Engine.Process(img);
                var text = CleanText(page.GetText());
                var confidence = page.GetMeanConfidence();
                return new TextWithConfidence
                {
                    Text = text ?? "No text detected",
                    Confidence = confidence
                };
            }
            catch (Exception ex)
            {
                throw new Exception($"Error during confidence-based OCR processing: {ex.Message}", ex);
            }
        }

        public string ExtractTextFromImageWithPreprocessing(string imagePath)
        {
            ValidateImagePath(imagePath);
            string processedPath = null;

            try
            {
                processedPath = PreprocessAndSaveImage(imagePath);

                using var lease = _pool.Lease("eng", EngineMode.Default);
                ConfigureEngineForText(lease.Engine);

                using var img = Pix.LoadFromFile(processedPath);
                using var page = lease.Engine.Process(img, PageSegMode.Auto);
                var result = CleanText(page.GetText());
                return result ?? "No text detected";
            }
            catch (Exception ex)
            {
                throw new Exception($"Error during preprocessed OCR: {ex.Message}", ex);
            }
            finally
            {
                SafeDeleteFile(processedPath);
            }
        }

        public string ExtractTextFromImageTDMWithPreprocessing(string imagePath)
        {
            ValidateImagePath(imagePath);
            string processedPath = null;

            try
            {
                processedPath = PreprocessAndSaveImage(imagePath);

                using var lease = _pool.Lease("eng", EngineMode.Default);
                ConfigureEngineForText(lease.Engine);

                using var img = Pix.LoadFromFile(processedPath);
                using var page = lease.Engine.Process(img, PageSegMode.SingleBlock);
                var result = CleanText(page.GetText());
                return result ?? "No text detected";
            }
            catch (Exception ex)
            {
                throw new Exception($"Error during TDM preprocessed OCR: {ex.Message}", ex);
            }
            finally
            {
                SafeDeleteFile(processedPath);
            }
        }

        public string ExtractTextFromBlurredImage(string imagePath)
        {
            ValidateImagePath(imagePath);
            string processedPath = null;

            try
            {
                processedPath = PreprocessAndSaveImage(imagePath);

                using var lease = _pool.Lease("eng", EngineMode.TesseractAndLstm);
                ConfigureEngineForBlurredText(lease.Engine);

                using var img = Pix.LoadFromFile(processedPath);
                string result = null;

                // Try multiple page segmentation modes
                var segmentationModes = new[] {
                    PageSegMode.Auto,
                    PageSegMode.SingleBlock,
                    PageSegMode.SingleLine,
                    PageSegMode.SingleWord
                };

                foreach (var mode in segmentationModes)
                {
                    try
                    {
                        using var page = lease.Engine.Process(img, mode);
                        var currentResult = CleanText(page.GetText());
                        if (!string.IsNullOrWhiteSpace(currentResult) && currentResult.Length >= 3)
                        {
                            result = currentResult;
                            break;
                        }
                    }
                    catch
                    {
                        // Continue with next mode
                    }
                }

                return result ?? "No text detected";
            }
            catch (Exception ex)
            {
                throw new Exception($"Error extracting text from blurred image: {ex.Message}", ex);
            }
            finally
            {
                SafeDeleteFile(processedPath);
            }
        }

        public string ExtractTextWithLanguage(string imagePath, string language)
        {
            ValidateImagePath(imagePath);
            ValidateLanguage(language);

            try
            {
                using var lease = _pool.Lease(language, EngineMode.Default);
                using var img = Pix.LoadFromFile(imagePath);
                using var page = lease.Engine.Process(img);
                return CleanText(page.GetText()) ?? "No text detected";
            }
            catch (Exception ex)
            {
                throw new Exception($"Error during OCR processing with language '{language}': {ex.Message}", ex);
            }
        }

        public bool IsImageReadable(string imagePath)
        {
            try
            {
                ValidateImagePath(imagePath);
                var result = ExtractTextWithConfidence(imagePath);
                return !string.IsNullOrWhiteSpace(result.Text) &&
                       result.Text != "No text detected" &&
                       result.Confidence >= 50.0f;
            }
            catch
            {
                return false;
            }
        }

        public List<string> GetAvailableLanguages()
        {
            var languages = new List<string>();
            try
            {
                var tessdataDir = new DirectoryInfo(_tessDataPath);
                if (tessdataDir.Exists)
                {
                    var languageFiles = tessdataDir.GetFiles("*.traineddata");
                    foreach (var file in languageFiles)
                    {
                        var language = Path.GetFileNameWithoutExtension(file.Name);
                        if (language != "osd" && language != "equ")
                        {
                            languages.Add(language);
                        }
                    }
                }

                if (!languages.Any())
                {
                    languages.Add("eng");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error getting languages: {ex.Message}");
                languages.Add("eng");
            }
            return languages;
        }

        public OcrComparisonResult CompareOcrResults(string imagePath)
        {
            ValidateImagePath(imagePath);
            string processedPath = null;

            try
            {
                var originalResult = ExtractTextWithConfidence(imagePath);
                processedPath = PreprocessAndSaveImage(imagePath);
                var processedResult = ExtractTextWithConfidence(processedPath);

                return new OcrComparisonResult
                {
                    OriginalText = originalResult.Text,
                    ProcessedText = processedResult.Text,
                    OriginalConfidence = originalResult.Confidence,
                    ProcessedConfidence = processedResult.Confidence
                };
            }
            catch (Exception ex)
            {
                throw new Exception($"Error comparing OCR results: {ex.Message}", ex);
            }
            finally
            {
                SafeDeleteFile(processedPath);
            }
        }

        public CompressionResult ProcessImageWithCompression(string imagePath)
        {
            ValidateImagePath(imagePath);

            string compressedImagePath = null;
            string textFilePath = null;

            try
            {
                // Preprocess image via OpenCV (fast, no GDI+ GetPixel/SetPixel)
                var processedBytes = OpenCvOcrPreprocessor.PreprocessToPngBytes(File.ReadAllBytes(imagePath));

                // Save compressed image
                compressedImagePath = Path.Combine(
                    Path.GetDirectoryName(imagePath),
                    Path.GetFileNameWithoutExtension(imagePath) + "_compressed.jpg");

                // Further compress the image
                var compressedBytes = CompressImage(processedBytes, 75L); // Increased quality for better OCR
                File.WriteAllBytes(compressedImagePath, compressedBytes);

                // Extract text using enhanced method for blurred images
                var text = ExtractTextFromBlurredImage(compressedImagePath);

                // If text extraction fails with blurred method, try regular method
                if (string.IsNullOrWhiteSpace(text) || text == "No text detected")
                {
                    text = ExtractTextFromImageTDMWithPreprocessing(compressedImagePath);
                }

                // Save text
                textFilePath = Path.Combine(
                    Path.GetDirectoryName(imagePath),
                    Path.GetFileNameWithoutExtension(imagePath) + "_extracted.txt");

                File.WriteAllText(textFilePath, text ?? "No text could be extracted");

                return new CompressionResult
                {
                    Text = text ?? "No text could be extracted",
                    CompressedImagePath = compressedImagePath,
                    TextFilePath = textFilePath
                };
            }
            catch (Exception ex)
            {
                // Clean up on error
                SafeDeleteFile(compressedImagePath);
                SafeDeleteFile(textFilePath);
                throw new Exception($"Error processing image with compression: {ex.Message}", ex);
            }
        }

        public string PreprocessAndSaveImage(string imagePath)
        {
            ValidateImagePath(imagePath);

            try
            {
                var imageBytes = File.ReadAllBytes(imagePath);
                var processedBytes = OpenCvOcrPreprocessor.PreprocessToPngBytes(imageBytes);

                var processedPath = Path.Combine(
                    Path.GetDirectoryName(imagePath) ?? Path.GetTempPath(),
                    Path.GetFileNameWithoutExtension(imagePath) + "_processed.png");

                File.WriteAllBytes(processedPath, processedBytes);
                return processedPath;
            }
            catch (Exception ex)
            {
                throw new Exception($"Error preprocessing image: {ex.Message}", ex);
            }
        }

        public SaveResult SaveTextAsDocx(string text)
        {
            var cleanedText = CleanText(text);
            if (cleanedText == null)
            {
                return new SaveResult { Success = false, FilePath = "No valid text to save." };
            }

            try
            {
                var fileName = $"extracted_text_{DateTime.Now:yyyyMMdd_HHmmss}.docx";
                var uploadsDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads");
                Directory.CreateDirectory(uploadsDir);
                var filePath = Path.Combine(uploadsDir, fileName);

                using (var wordDocument = WordprocessingDocument.Create(filePath, WordprocessingDocumentType.Document))
                {
                    var mainPart = wordDocument.AddMainDocumentPart();
                    var body = new Body();
                    var normalized = cleanedText.Replace("\r\n", "\n").Replace('\r', '\n');
                    foreach (var line in normalized.Split('\n'))
                    {
                        var textNode = new Text(line) { Space = SpaceProcessingModeValues.Preserve };
                        body.AppendChild(new Paragraph(new Run(textNode)));
                    }
                    mainPart.Document = new Document(body);
                    mainPart.Document.Save();
                }

                return new SaveResult { Success = true, FilePath = fileName };
            }
            catch (Exception ex)
            {
                return new SaveResult { Success = false, FilePath = $"Error creating file: {ex.Message}" };
            }
        }

        public SaveResult SaveTextAsTxt(string text)
        {
            var cleanedText = CleanText(text);
            if (cleanedText == null)
            {
                return new SaveResult { Success = false, FilePath = null };
            }

            try
            {
                var fileName = $"extracted_text_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
                var uploadsDir = Path.Combine(Directory.GetCurrentDirectory(), "Uploads");
                Directory.CreateDirectory(uploadsDir);
                var filePath = Path.Combine(uploadsDir, fileName);

                File.WriteAllText(filePath, cleanedText);

                return new SaveResult { Success = true, FilePath = filePath };
            }
            catch (Exception ex)
            {
                return new SaveResult { Success = false, FilePath = $"Error creating file: {ex.Message}" };
            }
        }

        #region Private Helper Methods

        private void ConfigureEngineForText(TesseractEngine engine)
        {
            try
            {
                engine.SetVariable("tessedit_char_whitelist", "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,!?()-+*/=@#$%&");
                engine.SetVariable("preserve_interword_spaces", "1");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Warning: Could not configure engine: {ex.Message}");
            }
        }

        private void ConfigureEngineForBlurredText(TesseractEngine engine)
        {
            try
            {
                engine.SetVariable("tessedit_char_whitelist", "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,!?()-+*/=@#$%&");
                engine.SetVariable("preserve_interword_spaces", "1");
                engine.SetVariable("textord_min_linesize", "2.0");
                engine.SetVariable("textord_heavy_nr", "1");
                engine.SetVariable("edges_max_children_per_outline", "40");
                engine.SetVariable("textord_min_blobs_in_row", "2");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Warning: Could not configure blurred text engine: {ex.Message}");
            }
        }

        private string CleanText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var cleanedText = text
                .Replace("\n\n\n", "\n\n")
                .Replace("\n\n", "\n")
                .Replace("   ", " ")
                .Replace("  ", " ")
                .Trim();

            if (string.IsNullOrWhiteSpace(cleanedText) ||
                !cleanedText.Any(char.IsLetter) ||
                cleanedText.Length < 2)
            {
                return null;
            }

            return cleanedText;
        }

        private byte[] CompressImage(byte[] imageBytes, long quality = 75L)
        {
            try
            {
                using (var ms = new MemoryStream(imageBytes))
                using (var image = Image.FromStream(ms))
                {
                    var encoder = GetEncoder(ImageFormat.Jpeg);
                    if (encoder == null)
                        return imageBytes;

                    var encoderParameters = new EncoderParameters(1);
                    encoderParameters.Param[0] = new EncoderParameter(Encoder.Quality, quality);

                    using (var outputMs = new MemoryStream())
                    {
                        image.Save(outputMs, encoder, encoderParameters);
                        return outputMs.ToArray();
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Compression failed, using original: {ex.Message}");
                return imageBytes;
            }
        }

        private ImageCodecInfo GetEncoder(ImageFormat format)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            foreach (ImageCodecInfo codec in codecs)
            {
                if (codec.FormatID == format.Guid)
                    return codec;
            }
            return null;
        }

        #region Validation Methods

        private void ValidateImagePath(string imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
                throw new ArgumentException("Image path cannot be null or empty", nameof(imagePath));

            if (!File.Exists(imagePath))
                throw new FileNotFoundException($"Image file not found: {imagePath}");

            // Basic file type validation
            var extension = Path.GetExtension(imagePath)?.ToLower();
            var validExtensions = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".tiff", ".tif", ".gif" };

            if (!validExtensions.Contains(extension))
                throw new ArgumentException($"Unsupported image format: {extension}");

            // Verify file is not empty
            var fileInfo = new FileInfo(imagePath);
            if (fileInfo.Length == 0)
                throw new ArgumentException("Image file is empty");
        }

        private void ValidateLanguage(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
                throw new ArgumentException("Language cannot be null or empty", nameof(language));

            var languagePath = Path.Combine(_tessDataPath, $"{language}.traineddata");
            if (!File.Exists(languagePath))
                throw new FileNotFoundException($"Language file not found: {languagePath}");
        }

        private void SafeDeleteFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return;

            try
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Warning: Could not delete file {filePath}: {ex.Message}");
            }
        }

        #endregion

        #endregion

        #region IDisposable Implementation

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing && _ownsPool)
                {
                    _pool.Dispose();
                }
                _disposed = true;
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        ~ImageTextService()
        {
            Dispose(false);
        }

        #endregion
    }
}