using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.Fonts;


namespace SpriteAtlasTool
{
    class Program
    {

        class TextureEntry
        {
            public Image<Rgba32> Image { get; set; } = default!;
            public string SrcPath { get; set; } = "";
            public string OutPath { get; set; } = "";
            public string Name { get; set; } = "";
        }

        class SpriteBox
        {
            public int Index { get; set; }
            public double U0 { get; set; }
            public double V0 { get; set; }
            public double U1 { get; set; }
            public double V1 { get; set; } // Atlus adds a space for this in actual data table, because fuck us I guess?
        }

        class LabelConfig
        {
            public string TextColor { get; set; } = "#FFFFFF";
            public string OutlineColor { get; set; } = "#000000";
        }


        private static JsonElement GetDataRoot(JsonDocument doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() == 0)
                    throw new Exception("I have no idea what that json is, gomen.");
                return root[0];
            }

            return root;
        }

        private static double GetNumberOrDefault(JsonElement obj, string name, double defaultValue = 0)
        {
            if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number)
            {
                return prop.GetDouble();
            }
            return defaultValue;
        }

        private static Dictionary<string, TextureEntry> BuildTextureMap(JsonElement data, string textureDir)
        {
            var texMap = new Dictionary<string, TextureEntry>();

            var properties = data.GetProperty("Properties");
            var texArray = properties.GetProperty("mTexArray");

            foreach (var tex in texArray.EnumerateArray())
            {
                string objName = tex.GetProperty("ObjectName").GetString() ?? "";
                // Parses the name like this "Texture2D'T_UI_Battle_PartyPanel_00_texture'"
                string[] parts = objName.Split('\'');
                if (parts.Length < 2)
                    continue;

                string inner = parts[1];
                string filename = inner + ".png";
                string imgPath = Path.Combine(textureDir, filename);

                if (!File.Exists(imgPath))
                {
                    Console.WriteLine($"Texture not found: {imgPath}");
                    continue;
                }

                var img = Image.Load<Rgba32>(imgPath);
                string outPath = Path.Combine(textureDir, inner + "_annotated.png");

                texMap[objName] = new TextureEntry
                {
                    Image = img,
                    SrcPath = imgPath,
                    OutPath = outPath,
                    Name = inner
                };
            }

            return texMap;
        }

        private static Dictionary<string, List<SpriteBox>> CollectSpriteBoxes(JsonElement data)
        {
            var boxesByTex = new Dictionary<string, List<SpriteBox>>();

            var properties = data.GetProperty("Properties");
            var sprDatasOuter = properties.GetProperty("SprDatas");

            foreach (var keyVal in sprDatasOuter.EnumerateArray())
            {
                var value = keyVal.GetProperty("Value");
                var sprList = value.GetProperty("SprDatas");

                int jsonIndex = 0;
                foreach (var spr in sprList.EnumerateArray())
                {
                    double w = GetNumberOrDefault(spr, "Width", 0);
                    double h = GetNumberOrDefault(spr, "Height", 0);

                    // Skips dummy entires but keeps the index counted so the numbers match.
                    if (w <= 0 || h <= 0)
                    {
                        jsonIndex++;
                        continue;
                    }

                    var texObj = spr.GetProperty("Texture");
                    string texName = texObj.GetProperty("ObjectName").GetString() ?? "";

                    double u0 = GetNumberOrDefault(spr, "U0", 0);
                    double v0 = GetNumberOrDefault(spr, "V0", 0);
                    double u1 = GetNumberOrDefault(spr, "U1", 0);
                    double v1 = GetNumberOrDefault(spr, "V1", 0);

                    if (!boxesByTex.TryGetValue(texName, out var list))
                    {
                        list = new List<SpriteBox>();
                        boxesByTex[texName] = list;
                    }

                    list.Add(new SpriteBox
                    {
                        Index = jsonIndex,
                        U0 = u0,
                        V0 = v0,
                        U1 = u1,
                        V1 = v1
                    });

                    jsonIndex++;
                }
            }

            return boxesByTex;
        }

        private static bool TryParseColor(string? value, out Color color)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                try
                {
                    color = Color.ParseHex(value);
                    return true;
                }
                catch
                {
                    // catch deez
                }
            }

            color = Color.White;
            return false;
        }

        private static (Color textColor, Color outlineColor) LoadLabelColors(string baseDir)
        {
            string configPath = Path.Combine(baseDir, "label_config.json");

            Color defaultText = Color.White;
            Color defaultOutline = Color.Black;

            if (!File.Exists(configPath))
                return (defaultText, defaultOutline);

            try
            {
                string json = File.ReadAllText(configPath);
                var config = JsonSerializer.Deserialize<LabelConfig>(json);

                Color textColor = defaultText;
                Color outlineColor = defaultOutline;

                if (config != null)
                {
                    if (!TryParseColor(config.TextColor, out textColor))
                        textColor = defaultText;

                    if (!TryParseColor(config.OutlineColor, out outlineColor))
                        outlineColor = defaultOutline;
                }

                return (textColor, outlineColor);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to read label_config.json: {ex.Message}");
                return (defaultText, defaultOutline);
            }
        }

        private static void DrawTextWithOutline(
            IImageProcessingContext ctx,
            string text,
            Font font,
            PointF origin,
            Color textColor,
            Color outlineColor)
        {
            var offsets = new[]
            {
                new PointF(-2, 0),
                new PointF(2, 0),
                new PointF(0, -2),
                new PointF(0, 2),
                new PointF(-2, -2),
                new PointF(-2, 2),
                new PointF(2, -2),
                new PointF(2, 2),
                new PointF(-1, 0),
                new PointF(1, 0),
                new PointF(0, -1),
                new PointF(0, 1),
                new PointF(-1, -1),
                new PointF(-1, 1),
                new PointF(1, -1),
                new PointF(1, 1)
            };

            foreach (var offset in offsets)
            {
                ctx.DrawText(
                    text,
                    font,
                    outlineColor,
                    new PointF(origin.X + offset.X, origin.Y + offset.Y));
            }

            ctx.DrawText(text, font, textColor, origin);
        }

        private static Font CreateScaledFont(Font baseFont, string text, float boxWidth, float boxHeight)
        {
            float minDimension = Math.Min(boxWidth, boxHeight);
            if (minDimension <= 0)
                return baseFont;

            float targetHeight = Math.Clamp(minDimension * 0.33f, 12f, minDimension);
            var baseMetrics = TextMeasurer.MeasureSize(text, new TextOptions(baseFont));

            if (baseMetrics.Height <= 0)
                return baseFont;

            float scaledSize = baseFont.Size * (targetHeight / baseMetrics.Height);
            return new Font(baseFont, scaledSize);
        }

        private static FontRectangle MeasureText(Font font, string text)
        {
            return TextMeasurer.MeasureSize(text, new TextOptions(font));
        }

        private static void ExportSprites(
            Dictionary<string, TextureEntry> texMap,
            Dictionary<string, List<SpriteBox>> boxesByTex,
            string outRoot,
            string jsonStem)
        {
            foreach (var kvp in boxesByTex)
            {
                string texName = kvp.Key;
                var boxes = kvp.Value;

                if (!texMap.TryGetValue(texName, out var entry))
                {
                    Console.WriteLine($"No texture image for {texName}, which you need so get it.");
                    continue;
                }

                string textureName = entry.Name;

                string textureFolder = Path.Combine(outRoot, $"atlas_{jsonStem}__{textureName}");
                Directory.CreateDirectory(textureFolder);

                using (var srcImg = Image.Load<Rgba32>(entry.SrcPath))
                {
                    int wImg = srcImg.Width;
                    int hImg = srcImg.Height;

                    foreach (var spr in boxes)
                    {
                        double u0 = spr.U0;
                        double v0 = spr.V0;
                        double u1 = spr.U1;
                        double v1 = spr.V1;

                        int x0 = (int)Math.Floor(u0 * wImg);
                        int y0 = (int)Math.Floor(v0 * hImg);
                        int x1 = (int)Math.Ceiling(u1 * wImg);
                        int y1 = (int)Math.Ceiling(v1 * hImg);

                        x0 = Math.Clamp(x0, 0, wImg);
                        y0 = Math.Clamp(y0, 0, hImg);
                        x1 = Math.Clamp(x1, 0, wImg);
                        y1 = Math.Clamp(y1, 0, hImg);

                        if (x1 <= x0 || y1 <= y0)
                        {
                            Console.WriteLine($"Sprite {spr.Index} crop is empty after clamping, skipping.");
                            continue;
                        }

                        int width = x1 - x0;
                        int height = y1 - y0;

                        var rect = new Rectangle(x0, y0, width, height);

                        using (var crop = srcImg.Clone(ctx => ctx.Crop(rect)))
                        {
                            string outSpritePath = Path.Combine(textureFolder, $"{spr.Index}.png");
                            crop.Save(outSpritePath);
                            Console.WriteLine($"Saved sprite {spr.Index} in {outSpritePath}");
                        }
                    }
                }
            }
        }

        private static Font CreateLabelFont()
        {
            try
            {
                return SystemFonts.CreateFont("Arial", 18f, FontStyle.Bold);
            }
            catch
            {
                // Apparently I need a fallback for systems without Arial?
                var fam = SystemFonts.Families.First();
                return fam.CreateFont(18f, FontStyle.Bold);
            }
        }

        private static void DrawBoxesOnTextures(
            Dictionary<string, TextureEntry> texMap,
            Dictionary<string, List<SpriteBox>> boxesByTex,
            Color textColor,
            Color outlineColor)
        {
            Font font = CreateLabelFont();

            foreach (var kvp in boxesByTex)
            {
                string texName = kvp.Key;
                var boxes = kvp.Value;

                if (!texMap.TryGetValue(texName, out var entry))
                {
                    Console.WriteLine($"No texture image loaded for {texName}, skipping overlay.");
                    continue;
                }

                var img = entry.Image;
                int wImg = img.Width;
                int hImg = img.Height;
                string outPath = entry.OutPath;

                img.Mutate(ctx =>
                {
                    foreach (var spr in boxes)
                    {
                        double u0 = spr.U0;
                        double v0 = spr.V0;
                        double u1 = spr.U1;
                        double v1 = spr.V1;

                        int x0 = (int)(u0 * wImg);
                        int y0 = (int)(v0 * hImg);
                        int x1 = (int)(u1 * wImg);
                        int y1 = (int)(v1 * hImg);

                        // Not all squares are rectangles, but square rectangle is.
                        float boxWidth = x1 - x0;
                        float boxHeight = y1 - y0;
                        var rectF = new RectangleF(x0, y0, boxWidth, boxHeight);
                        ctx.Draw(Color.Red, 2f, rectF);

                        // This isn't center but it's basically center if you think about it.
                        float cx = (x0 + x1) / 2f;
                        float cy = (y0 + y1) / 2f;
                        string text = spr.Index.ToString();

                        Font scaledFont = CreateScaledFont(font, text, boxWidth, boxHeight);
                        FontRectangle textSize = MeasureText(scaledFont, text);
                        var origin = new PointF(cx - textSize.Width / 2f, cy - textSize.Height / 2f);

                        DrawTextWithOutline(ctx, text, scaledFont, origin, textColor, outlineColor);
                    }
                });

                img.Save(outPath);
                Console.WriteLine($"Saved annotated texture {outPath}");
            }
        }

        private static void RunSplitMode(string jsonPath)
        {
            if (!File.Exists(jsonPath))
            {
                throw new FileNotFoundException(
                    $"Could not find JSON file at {jsonPath}. " +
                    "Provide a valid JSON path or place the JSON next to this executable."
                );
            }

            string baseDir = Path.GetDirectoryName(jsonPath) ?? AppContext.BaseDirectory;
            string appDir = AppContext.BaseDirectory;
            string jsonStem = Path.GetFileNameWithoutExtension(jsonPath);
            string jsonText = File.ReadAllText(jsonPath);
            using var doc = JsonDocument.Parse(jsonText);
            var data = GetDataRoot(doc);

            var texMap = BuildTextureMap(data, baseDir);
            var boxesByTex = CollectSpriteBoxes(data);

            ExportSprites(texMap, boxesByTex, baseDir, jsonStem);
            var (textColor, outlineColor) = LoadLabelColors(appDir);
            DrawBoxesOnTextures(texMap, boxesByTex, textColor, outlineColor);

            foreach (var entry in texMap.Values)
                entry.Image.Dispose();
        }

        private static (int width, int height) InferCanvasSize(
            List<SpriteBox> boxes,
            string folder)
        {
            var wCandidates = new List<double>();
            var hCandidates = new List<double>();

            foreach (var spr in boxes)
            {
                string pngPath = Path.Combine(folder, $"{spr.Index}.png");
                if (!File.Exists(pngPath))
                    continue;

                using (var im = Image.Load<Rgba32>(pngPath))
                {
                    int widthPx = im.Width;
                    int heightPx = im.Height;

                    double du = spr.U1 - spr.U0;
                    double dv = spr.V1 - spr.V0;

                    if (du > 0)
                        wCandidates.Add(widthPx / du);
                    if (dv > 0)
                        hCandidates.Add(heightPx / dv);
                }
            }

            if (wCandidates.Count == 0 || hCandidates.Count == 0)
                throw new Exception("The canvas size is broken, make an issue on github.");

            int wImg = (int)Math.Round(wCandidates.Average());
            int hImg = (int)Math.Round(hCandidates.Average());

            return (wImg, hImg);
        }

        private static void RecompileTextureFromFolder(string folderPath, string baseDir)
        {
            var folderDir = new DirectoryInfo(folderPath);
            if (!folderDir.Exists)
                throw new DirectoryNotFoundException($"Folder not found: {folderPath}");

            string searchDir = folderDir.Parent?.FullName ?? baseDir;

            string name = folderDir.Name;
            string prefix = "atlas_";

            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception(
                    $"Folder '{name}' does not start with '{prefix}'. " +
                    "This program expects folders created by the split mode."
                );
            }

            string rest = name.Substring(prefix.Length);
            string[] parts = rest.Split(new[] { "__" }, 2, StringSplitOptions.None);
            if (parts.Length != 2)
            {
                throw new Exception(
                    $"Folder '{name}' is not in the form atlas_<json>__<texture>."
                );
            }

            string jsonStem = parts[0];
            string textureName = parts[1];

            string jsonPath = Path.Combine(searchDir, jsonStem + ".json");
            if (!File.Exists(jsonPath))
            {
                throw new FileNotFoundException(
                    $"Could not find JSON '{Path.GetFileName(jsonPath)}' for folder '{name}'."
                );
            }

            Console.WriteLine($"Recompiling using JSON: {Path.GetFileName(jsonPath)}");
            Console.WriteLine($"Target texture: {textureName}");

            string jsonText = File.ReadAllText(jsonPath);
            using var doc = JsonDocument.Parse(jsonText);
            var data = GetDataRoot(doc);
            var boxesByTex = CollectSpriteBoxes(data);

            string texObjName = $"Texture2D'{textureName}'";
            if (!boxesByTex.TryGetValue(texObjName, out var boxes))
            {
                throw new KeyNotFoundException(
                    $"Texture '{texObjName}' not found in JSON '{Path.GetFileName(jsonPath)}'."
                );
            }

            int wImg, hImg;
            string texPngPath = Path.Combine(searchDir, textureName + ".png");
            if (File.Exists(texPngPath))
            {
                using (var baseImg = Image.Load<Rgba32>(texPngPath))
                {
                    wImg = baseImg.Width;
                    hImg = baseImg.Height;
                }
                Console.WriteLine($"Using original texture size {wImg}x{hImg}");
            }
            else
            {
                (wImg, hImg) = InferCanvasSize(boxes, folderDir.FullName);
                Console.WriteLine($"Inferred texture size {wImg}x{hImg}");
            }

            // God this SUCKS
            using var outImg = new Image<Rgba32>(wImg, hImg);

            foreach (var spr in boxes)
            {
                string pngPath = Path.Combine(folderDir.FullName, $"{spr.Index}.png");
                if (!File.Exists(pngPath))
                {
                    Console.WriteLine($"Missing sprite PNG {Path.GetFileName(pngPath)}.");
                    continue;
                }

                using (var spriteIm = Image.Load<Rgba32>(pngPath))
                {
                    int x0 = (int)(spr.U0 * wImg);
                    int y0 = (int)(spr.V0 * hImg);

                    outImg.Mutate(ctx =>
                    {
                        ctx.DrawImage(spriteIm, new Point(x0, y0), 1.0f);
                    });
                }
            }

            string outPath = Path.Combine(searchDir, $"{textureName}_recompiled.png");
            outImg.Save(outPath);
            Console.WriteLine($"Saved recompiled texture: {outPath}");
        }

        static void Main(string[] args)
        {
            string baseDir = AppContext.BaseDirectory;
            string defaultJsonPath = Path.Combine(baseDir, "SPR_UI_Camp_PartyPanel.json"); // I'm too lazy to refactor this, it doesn't hurt anything

            if (args.Length > 0)
            {
                string folder = args[0];
                if (Directory.Exists(folder))
                {
                    RecompileTextureFromFolder(folder, baseDir);
                    return;
                }

                if (File.Exists(folder))
                {
                    RunSplitMode(folder);
                    return;
                }
            }

            RunSplitMode(defaultJsonPath);
        }
    }
}
