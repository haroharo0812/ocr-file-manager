using OcrFileManager.Core.Configuration;
using OcrFileManager.Core.Data;

namespace OcrFileManager.Tests;

/// <summary>設定の読み書きと DB スクリプト分割。</summary>
public class SettingsTests
{
    [Fact]
    public void ApplyFrom_DBの値を反映する()
    {
        var settings = new OcrSettings();

        settings.ApplyFrom(new Dictionary<string, string?>
        {
            [OcrSettings.KeyLanguageTag] = "en-US",
            [OcrSettings.KeyRenderDpi] = "200",
            [OcrSettings.KeyNormalizeText] = "false",
            [OcrSettings.KeySaveTextLines] = "0",
            [OcrSettings.KeyParallelism] = "4",
            [OcrSettings.KeyTargetExtensions] = ".pdf",
        });

        Assert.Equal("en-US", settings.LanguageTag);
        Assert.Equal(200, settings.RenderDpi);
        Assert.False(settings.NormalizeText);
        Assert.False(settings.SaveTextLines);
        Assert.Equal(4, settings.MaxDegreeOfParallelism);
        Assert.Equal(".pdf", settings.TargetExtensions);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    [InlineData("yes", true)]
    [InlineData("on", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("なにか", false)]
    public void ApplyFrom_真偽値の解釈(string value, bool expected)
    {
        var settings = new OcrSettings();

        settings.ApplyFrom(new Dictionary<string, string?> { [OcrSettings.KeyNormalizeText] = value });

        Assert.Equal(expected, settings.NormalizeText);
    }

    [Fact]
    public void ApplyFrom_範囲外の値は上下限に丸める()
    {
        var settings = new OcrSettings();

        settings.ApplyFrom(new Dictionary<string, string?>
        {
            [OcrSettings.KeyRenderDpi] = "99999",
            [OcrSettings.KeyMaxDimension] = "1",
            [OcrSettings.KeyParallelism] = "0",
            [OcrSettings.KeyMaxFileSizeMb] = "-5",
        });

        Assert.Equal(600, settings.RenderDpi);
        Assert.Equal(1000, settings.MaxDimension);
        Assert.Equal(1, settings.MaxDegreeOfParallelism);
        Assert.Equal(1, settings.MaxFileSizeMb);
    }

    [Fact]
    public void ApplyFrom_空値や未知キーは既定値を保つ()
    {
        var settings = new OcrSettings { LanguageTag = "ja", RenderDpi = 300 };

        settings.ApplyFrom(new Dictionary<string, string?>
        {
            [OcrSettings.KeyLanguageTag] = "  ",
            [OcrSettings.KeyRenderDpi] = "abc",
            ["Unknown.Key"] = "x",
        });

        Assert.Equal("ja", settings.LanguageTag);
        Assert.Equal(300, settings.RenderDpi);
    }

    [Fact]
    public void ToDictionary_全キーを出力し往復できる()
    {
        var original = new OcrSettings
        {
            LanguageTag = "en-US",
            RenderDpi = 250,
            MinDimension = 800,
            SaveTextLines = false,
            SkipUnchangedFiles = false,
            RetentionDays = 90,
        };

        var restored = new OcrSettings();
        restored.ApplyFrom(original.ToDictionary());

        Assert.Equal(original.LanguageTag, restored.LanguageTag);
        Assert.Equal(original.RenderDpi, restored.RenderDpi);
        Assert.Equal(original.MinDimension, restored.MinDimension);
        Assert.Equal(original.SaveTextLines, restored.SaveTextLines);
        Assert.Equal(original.SkipUnchangedFiles, restored.SkipUnchangedFiles);
        Assert.Equal(original.RetentionDays, restored.RetentionDays);
    }

    [Fact]
    public void TargetExtensionList_ドット無しや大文字を正規化する()
    {
        var settings = new OcrSettings { TargetExtensions = "PDF; .Tif , png ;pdf" };

        Assert.Equal([".pdf", ".tif", ".png"], settings.TargetExtensionList);
    }

    [Fact]
    public void Clone_元を変更しても影響しない()
    {
        var original = new OcrSettings { RenderDpi = 300 };
        var clone = original.Clone();

        clone.RenderDpi = 150;

        Assert.Equal(300, original.RenderDpi);
        Assert.Equal(150, clone.RenderDpi);
    }

    // ---- appsettings.json ----

    [Fact]
    public void AppConfig_ファイルが無ければ既定値を返す()
    {
        var config = AppConfig.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json"));

        Assert.Contains("OcrFileManager", config.ConnectionString);
        Assert.NotNull(config.Defaults);
        Assert.Null(config.LoadedFrom);
    }

    [Fact]
    public void AppConfig_保存して読み直せる()
    {
        var path = Path.Combine(Path.GetTempPath(), "ocrtest_" + Guid.NewGuid().ToString("N")[..8] + ".json");

        try
        {
            var config = new AppConfig { ConnectionString = "Server=x;Database=Y;" };
            config.Defaults.RenderDpi = 222;
            config.Save(path);

            var loaded = AppConfig.Load(path);

            Assert.Equal("Server=x;Database=Y;", loaded.ConnectionString);
            Assert.Equal(222, loaded.Defaults.RenderDpi);
            Assert.Equal(path, loaded.LoadedFrom);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void AppConfig_壊れたJSONでも既定値で起動できる()
    {
        var path = Path.Combine(Path.GetTempPath(), "ocrtest_broken_" + Guid.NewGuid().ToString("N")[..8] + ".json");

        try
        {
            File.WriteAllText(path, "{ これはJSONではない ");

            var config = AppConfig.Load(path);

            Assert.NotNull(config.Defaults);
            Assert.Contains("OcrFileManager", config.ConnectionString);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    // ---- SQL スクリプト ----

    [Fact]
    public void SplitBatches_単独行のGOで分割する()
    {
        var script = """
            SELECT 1
            GO
            SELECT 2
            go
            SELECT 3
            """;

        var batches = DatabaseInitializer.SplitBatches(script);

        Assert.Equal(3, batches.Count);
        Assert.Equal("SELECT 1", batches[0]);
        Assert.Equal("SELECT 3", batches[2]);
    }

    [Fact]
    public void SplitBatches_文字列中のGOでは分割しない()
    {
        var script = "SELECT N'GO GO'\nGO\nSELECT 2";

        var batches = DatabaseInitializer.SplitBatches(script);

        Assert.Equal(2, batches.Count);
        Assert.Contains("GO GO", batches[0]);
    }

    [Fact]
    public void SplitBatches_空バッチは作らない()
    {
        var batches = DatabaseInitializer.SplitBatches("GO\n\nGO\n  \nGO");

        Assert.Empty(batches);
    }

    [Fact]
    public void 埋め込みスクリプトを読み出せる()
    {
        var script = DatabaseInitializer.ReadScript("02_create_tables.sql");

        Assert.Contains("ocr_job_item", script);
        Assert.Contains("CREATE TABLE", script);
        Assert.DoesNotContain('﻿', script);   // BOM が本文に混ざっていないこと
    }

    [Fact]
    public void ApplyDatabaseName_DB名を差し替える()
    {
        var script = "USE [OcrFileManager];\nIF DB_ID(N'OcrFileManager') IS NULL";

        var replaced = DatabaseInitializer.ApplyDatabaseName(script, "OcrTestDb");

        Assert.Contains("USE [OcrTestDb];", replaced);
        Assert.Contains("N'OcrTestDb'", replaced);
    }

    [Fact]
    public void ApplyDatabaseName_同名や空なら何もしない()
    {
        const string script = "USE [OcrFileManager];";

        Assert.Equal(script, DatabaseInitializer.ApplyDatabaseName(script, "OcrFileManager"));
        Assert.Equal(script, DatabaseInitializer.ApplyDatabaseName(script, ""));
        Assert.Equal(script, DatabaseInitializer.ApplyDatabaseName(script, null));
    }

    [Fact]
    public void ApplyDatabaseName_不正な名前は例外()
    {
        Assert.Throws<ArgumentException>(() =>
            DatabaseInitializer.ApplyDatabaseName("USE [OcrFileManager];", "bad];DROP DATABASE x--"));
    }
}
