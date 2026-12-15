using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ICSharpCode.SharpZipLib.Zip;
using DnZip;
using Shouldly;
using Xunit;

namespace DnZip.Tests
{
  public class ZipArchiveServiceTests : IDisposable
  {
    private readonly TestWorkspace _workspace = new();
    private readonly ZipArchiveService _archiveService = new();

    [Fact]
    public void CreateArchive_ShouldIncludeExplicitFile_WhenRecursePathsIsFalse()
    {
      var testFile = Path.Combine(_workspace.RootPath, "test.txt");
      File.WriteAllText(testFile, "hello world");
      File.SetLastWriteTime(testFile, new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Local));
      var archivePath = Path.Combine(_workspace.RootPath, "output.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(new FileInfo(testFile), "test.txt")],
        recursePaths: false,
        getPassword: () => string.Empty,
        noDirEntries: false);

      File.Exists(archivePath).ShouldBeTrue();
      var entry = ZipArchiveReader.GetEntries(archivePath).Single();
      entry.Name.ShouldBe("test.txt");
      entry.IsCrypted.ShouldBeFalse();
      entry.Size.ShouldBe(new FileInfo(testFile).Length);
      entry.Content.ShouldBe("hello world");
      entry.DateTime.ShouldBe(File.GetLastWriteTimeUtc(testFile));
    }

    [Fact]
    public void CreateArchive_ShouldOnlyIncludeDirectoryEntry_WhenRecursePathsIsFalse()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source_flat");
      var subDirectory = Directory.CreateDirectory(Path.Combine(sourceDirectory.FullName, "subdir"));
      File.WriteAllText(Path.Combine(sourceDirectory.FullName, "root.txt"), "root");
      File.WriteAllText(Path.Combine(subDirectory.FullName, "sub.txt"), "sub");
      var archivePath = Path.Combine(_workspace.RootPath, "output_flat.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(sourceDirectory, sourceDirectory.Name)],
        recursePaths: false,
        getPassword: () => string.Empty,
        noDirEntries: false);

      var entry = ZipArchiveReader.GetEntries(archivePath).Single();
      entry.Name.ShouldBe("source_flat/");
      entry.IsDirectory.ShouldBeTrue();
      entry.Size.ShouldBe(0);
    }

    [Fact]
    public void CreateArchive_ShouldOmitDirectoryEntryForCurrentDirectory()
    {
      var archivePath = Path.Combine(_workspace.RootPath, "current.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(new DirectoryInfo(_workspace.RootPath), ".")],
        recursePaths: false,
        getPassword: () => string.Empty,
        noDirEntries: false);

      File.Exists(archivePath).ShouldBeFalse();
    }

    [Fact]
    public void CreateArchive_ShouldIncludeSubdirectories_WhenRecursePathsIsTrue()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source_recurse");
      var subDirectory = Directory.CreateDirectory(Path.Combine(sourceDirectory.FullName, "subdir"));
      var rootFile = Path.Combine(sourceDirectory.FullName, "root.txt");
      var subFile = Path.Combine(subDirectory.FullName, "sub.txt");
      File.WriteAllText(rootFile, "root");
      File.WriteAllText(subFile, "sub");
      Directory.SetLastWriteTime(subDirectory.FullName, new DateTime(2024, 6, 7, 8, 9, 10, DateTimeKind.Local));
      var archivePath = Path.Combine(_workspace.RootPath, "output_recurse.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(sourceDirectory, sourceDirectory.Name)],
        recursePaths: true,
        getPassword: () => string.Empty,
        noDirEntries: false);

      var entries = ZipArchiveReader.GetEntries(archivePath).OrderBy(entry => entry.Name).ToArray();
      entries.Select(entry => entry.Name)
        .ShouldBe(["source_recurse/", "source_recurse/root.txt", "source_recurse/subdir/", "source_recurse/subdir/sub.txt"]);
      entries.Single(entry => entry.Name == "source_recurse/root.txt").Content.ShouldBe("root");

      var rootDirectoryEntry = entries.Single(entry => entry.Name == "source_recurse/");
      rootDirectoryEntry.IsDirectory.ShouldBeTrue();

      var subDirectoryEntry = entries.Single(entry => entry.Name == "source_recurse/subdir/");
      subDirectoryEntry.IsDirectory.ShouldBeTrue();
      subDirectoryEntry.Size.ShouldBe(0);
      subDirectoryEntry.DateTime.ShouldBe(Directory.GetLastWriteTimeUtc(subDirectory.FullName));

      entries.Single(entry => entry.Name == "source_recurse/subdir/sub.txt").Content.ShouldBe("sub");
    }

    [Fact]
    public void CreateArchive_ShouldOmitDirectoryEntries_WhenNoDirEntriesIsTrue()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source_recurse");
      var subDirectory = Directory.CreateDirectory(Path.Combine(sourceDirectory.FullName, "subdir"));
      File.WriteAllText(Path.Combine(sourceDirectory.FullName, "root.txt"), "root");
      File.WriteAllText(Path.Combine(subDirectory.FullName, "sub.txt"), "sub");
      var archivePath = Path.Combine(_workspace.RootPath, "output_no_dir_entries.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(sourceDirectory, sourceDirectory.Name)],
        recursePaths: true,
        getPassword: () => string.Empty,
        noDirEntries: true);

      var entries = ZipArchiveReader.GetEntries(archivePath).OrderBy(entry => entry.Name).ToArray();
      entries.Select(entry => entry.Name)
        .ShouldBe(["source_recurse/root.txt", "source_recurse/subdir/sub.txt"]);
      entries.Any(entry => entry.IsDirectory).ShouldBeFalse();
    }

    [Fact]
    public void CreateArchive_ShouldSkipEmptyDirectories_WhenNoDirEntriesIsTrue()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source_empty");
      Directory.CreateDirectory(Path.Combine(sourceDirectory.FullName, "empty"));
      var archivePath = Path.Combine(_workspace.RootPath, "empty_no_dir_entries.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(sourceDirectory, sourceDirectory.Name)],
        recursePaths: true,
        getPassword: () => string.Empty,
        noDirEntries: true);

      File.Exists(archivePath).ShouldBeFalse();
    }

    [Fact]
    public void CreateArchive_ShouldIncludeMultipleFilesAndDirectories()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("data");
      File.WriteAllText(Path.Combine(sourceDirectory.FullName, "inside.txt"), "inside");
      var singleFilePath = Path.Combine(_workspace.RootPath, "single.txt");
      File.WriteAllText(singleFilePath, "single");
      var archivePath = Path.Combine(_workspace.RootPath, "mixed.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(sourceDirectory, sourceDirectory.Name), new ArchiveSource(new FileInfo(singleFilePath), Path.GetFileName(singleFilePath))],
        recursePaths: true,
        getPassword: () => string.Empty,
        noDirEntries: false);

      var entries = ZipArchiveReader.GetEntries(archivePath).OrderBy(entry => entry.Name).ToArray();
      entries.Select(entry => entry.Name).ShouldBe(["data/", "data/inside.txt", "single.txt"]);
      entries.Single(entry => entry.Name == "single.txt").Content.ShouldBe("single");
      entries.Single(entry => entry.Name == "data/inside.txt").Content.ShouldBe("inside");
    }

    [Fact]
    public void CreateArchive_ShouldEncryptEntries_WhenPasswordIsProvided()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source_encrypted");
      File.WriteAllText(Path.Combine(sourceDirectory.FullName, "secret.txt"), "very secret");
      var archivePath = Path.Combine(_workspace.RootPath, "output_encrypted.zip");

      _archiveService.CreateArchive(
        new FileInfo(archivePath),
        [new ArchiveSource(sourceDirectory, sourceDirectory.Name)],
        recursePaths: true,
        getPassword: () => "p@ssw0rd",
        noDirEntries: false);

      var entry = ZipArchiveReader.GetEntries(archivePath, "p@ssw0rd").Single(entry => !entry.IsDirectory);
      entry.Name.ShouldBe("source_encrypted/secret.txt");
      entry.IsCrypted.ShouldBeTrue();
      entry.Content.ShouldBe("very secret");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreateArchive_ShouldRejectInvalidZipWithoutChangingOutputOrLeavingTemporaryFiles(bool corruptLocalHeader)
    {
      var source = new FileInfo(Path.Combine(_workspace.RootPath, "input.txt"));
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "invalid.zip"));
      File.WriteAllText(source.FullName, "new input");
      if (corruptLocalHeader)
      {
        _archiveService.CreateArchive(output, [new ArchiveSource(source, source.Name)], recursePaths: false,
          getPassword: () => string.Empty, noDirEntries: false);
        using var archive = output.OpenWrite();
        archive.Write(new byte[sizeof(uint)]);
      }
      else
      {
        File.WriteAllText(output.FullName, "invalid archive");
      }

      var original = File.ReadAllBytes(output.FullName);

      var error = Should.Throw<ArchiveOperationException>(() =>
        _archiveService.CreateArchive(output, [new ArchiveSource(source, source.Name)], recursePaths: false,
          getPassword: () => string.Empty, noDirEntries: false));

      error.ExitCode.ShouldBe(ZipExitCode.InvalidArchive);
      error.Message.ShouldContain(output.FullName);
      File.ReadAllBytes(output.FullName).ShouldBe(original);
      Directory.GetFiles(_workspace.RootPath, ".dnzip-*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public void CreateArchive_ShouldRejectConflictingEntryNamesBeforeReplacingOutput()
    {
      var original = new FileInfo(Path.Combine(_workspace.RootPath, "original.txt"));
      var replacement = new FileInfo(Path.Combine(_workspace.RootPath, "replacement.txt"));
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "existing.zip"));
      File.WriteAllText(original.FullName, "old input");
      File.WriteAllText(replacement.FullName, "new input");
      _archiveService.CreateArchive(output, [new ArchiveSource(original, "same.txt")], recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false);
      var originalBytes = File.ReadAllBytes(output.FullName);

      var error = Should.Throw<ArchiveOperationException>(() => _archiveService.CreateArchive(output,
        [new ArchiveSource(original, "same.txt"), new ArchiveSource(replacement, "same.txt")],
        recursePaths: false, getPassword: () => string.Empty, noDirEntries: false));

      error.ExitCode.ShouldBe(ZipExitCode.InvalidArguments);
      error.Message.ShouldContain(original.FullName);
      error.Message.ShouldContain(replacement.FullName);
      error.Message.ShouldContain("same.txt");
      File.ReadAllBytes(output.FullName).ShouldBe(originalBytes);
    }

    [Theory]
    [InlineData(FileShare.None, (int)ZipExitCode.ReadError)]
    [InlineData(FileShare.Read, (int)ZipExitCode.OutputError)]
    public void CreateArchive_ShouldLeaveOriginalZipIntactWhenOutputIsLocked(FileShare sharing, int exitCode)
    {
      if (sharing == FileShare.Read && !OperatingSystem.IsWindows()) return;

      var source = new FileInfo(Path.Combine(_workspace.RootPath, "input.txt"));
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "existing.zip"));
      var inputs = new[] { new ArchiveSource(source, source.Name) };
      File.WriteAllText(source.FullName, "old input");
      _archiveService.CreateArchive(output, inputs, recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false);
      var original = File.ReadAllBytes(output.FullName);
      File.WriteAllText(source.FullName, "new input");

      using (output.Open(FileMode.Open, FileAccess.Read, sharing))
      {
        var error = Should.Throw<ArchiveOperationException>(() =>
          _archiveService.CreateArchive(output, inputs, recursePaths: false,
            getPassword: () => string.Empty, noDirEntries: false));

        ((int)error.ExitCode).ShouldBe(exitCode);
        error.Message.ShouldStartWith(sharing == FileShare.None
          ? "Cannot read existing ZIP archive"
          : "Cannot create or replace output archive");
        error.Message.ShouldContain(output.FullName);
      }

      File.ReadAllBytes(output.FullName).ShouldBe(original);
      Directory.GetFiles(_workspace.RootPath, ".dnzip-*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public void CreateArchive_ShouldWarnForLockedInputAndLeaveOriginalEntryUntouched()
    {
      var source = new FileInfo(Path.Combine(_workspace.RootPath, "input.txt"));
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "existing.zip"));
      var inputs = new[] { new ArchiveSource(source, source.Name) };
      File.WriteAllText(source.FullName, "old input");
      _archiveService.CreateArchive(output, inputs, recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false);
      var original = File.ReadAllBytes(output.FullName);
      File.WriteAllText(source.FullName, "new input");
      using var locked = source.Open(FileMode.Open, FileAccess.ReadWrite, FileShare.None);
      var skipped = new List<string>();

      var result = _archiveService.CreateArchive(output, inputs, recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false, reportUnreadable: skipped.Add);

      result.HasUnreadableInputs.ShouldBeTrue();
      result.AddedEntries.ShouldBeEmpty();
      result.UpdatedEntries.ShouldBeEmpty();
      skipped.ShouldBe([inputs[0].InputPath]);
      File.ReadAllBytes(output.FullName).ShouldBe(original);
      Directory.GetFiles(_workspace.RootPath, ".dnzip-*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public void CreateArchive_ShouldWriteAndVerifyLargeDeflatedFileAndRemoveScratchFile()
    {
      var source = new FileInfo(Path.Combine(_workspace.RootPath, "large.bin"));
      using (var input = source.Create())
      {
        input.SetLength(17 * 1024 * 1024);
        input.Position = input.Length - 1;
        input.WriteByte(42);
      }

      var output = new FileInfo(Path.Combine(_workspace.RootPath, "large.zip"));
      _archiveService.CreateArchive(output, [new ArchiveSource(source, source.Name)], recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false);

      using var archive = new ZipFile(output.FullName);
      var entry = archive.GetEntry(source.Name);
      entry.CompressionMethod.ShouldBe(CompressionMethod.Deflated);
      entry.Size.ShouldBe(source.Length);
      archive.TestArchive(testData: true).ShouldBeTrue();
      Directory.GetFiles(_workspace.RootPath, ".dnzip-*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public void CreateArchive_ShouldApplyInfoZipStoredSuffixesCaseSensitively()
    {
      var extensions = new[] { ".Z", ".zip", ".zoo", ".arc", ".lzh", ".arj", ".ZIP", ".z", ".gz" };
      var content = new string('a', 8192);
      var sources = new ArchiveSource[extensions.Length];
      for (var index = 0; index < extensions.Length; index++)
      {
        var name = $"source-{index}{extensions[index]}";
        var file = new FileInfo(Path.Combine(_workspace.RootPath, name));
        File.WriteAllText(file.FullName, content);
        sources[index] = new ArchiveSource(file, name);
      }

      var output = new FileInfo(Path.Combine(_workspace.RootPath, "suffixes.zip"));
      _archiveService.CreateArchive(output, sources, recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false);

      using var archive = new ZipFile(output.FullName);
      for (var index = 0; index < sources.Length; index++)
      {
        var entry = archive.GetEntry(sources[index].EntryPath);
        entry.CompressionMethod.ShouldBe(index < 6 ? CompressionMethod.Stored : CompressionMethod.Deflated, entry.Name);
        using var reader = new StreamReader(archive.GetInputStream(entry));
        reader.ReadToEnd().ShouldBe(content);
      }
    }

    [Theory]
    [InlineData("78", CompressionMethod.Stored)]
    [InlineData("0000000000", CompressionMethod.Stored)]
    [InlineData("0908020909020c08070d05020006030a0d0606090d070c0f000d0b03020b050100090a", CompressionMethod.Deflated)]
    public void CreateArchive_ShouldMatchInfoZipNearTheSizeCrossover(string hex, CompressionMethod expectedMethod)
    {
      var bytes = Convert.FromHexString(hex);
      var file = new FileInfo(Path.Combine(_workspace.RootPath, "source.bin"));
      File.WriteAllBytes(file.FullName, bytes);
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "crossover.zip"));

      _archiveService.CreateArchive(output, [new ArchiveSource(file, file.Name)], recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false);

      using var archive = new ZipFile(output.FullName);
      var entry = archive[0];
      entry.CompressionMethod.ShouldBe(expectedMethod);
      using var input = archive.GetInputStream(entry);
      using var copy = new MemoryStream();
      input.CopyTo(copy);
      copy.ToArray().ShouldBe(bytes);
    }

    [Theory]
    [InlineData(32769, CompressionMethod.Stored)]
    [InlineData(33000, CompressionMethod.Deflated)]
    [InlineData(1000000, CompressionMethod.Deflated)]
    public void CreateArchive_ShouldMatchInfoZipWhenIncompressibleDataFillsTheBlock(
      int size, CompressionMethod expectedMethod)
    {
      var bytes = new byte[size];
      new Random(42).NextBytes(bytes);
      var file = new FileInfo(Path.Combine(_workspace.RootPath, "random.bin"));
      File.WriteAllBytes(file.FullName, bytes);
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "random.zip"));

      _archiveService.CreateArchive(output, [new ArchiveSource(file, file.Name)], recursePaths: false,
        getPassword: () => string.Empty, noDirEntries: false);

      using var archive = new ZipFile(output.FullName);
      var entry = archive[0];
      entry.CompressionMethod.ShouldBe(expectedMethod);
      using var input = archive.GetInputStream(entry);
      using var copy = new MemoryStream();
      input.CopyTo(copy);
      copy.ToArray().ShouldBe(bytes);
    }

    [Theory]
    [InlineData("tiny.txt", 1, CompressionMethod.Stored)]
    [InlineData("original.zip", 100000, CompressionMethod.Stored)]
    [InlineData("long.txt", 100000, CompressionMethod.Deflated)]
    public void CreateArchive_ShouldReadBackEncryptedEntriesWithEitherCompressionMethod(
      string name, int size, CompressionMethod expectedMethod)
    {
      var content = new string('a', size);
      var file = new FileInfo(Path.Combine(_workspace.RootPath, name));
      File.WriteAllText(file.FullName, content);
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "encrypted-method.zip"));

      _archiveService.CreateArchive(output, [new ArchiveSource(file, file.Name)], recursePaths: false,
        getPassword: () => "test-password", noDirEntries: false);

      using var archive = new ZipFile(output.FullName) { Password = "test-password" };
      var entry = archive[0];
      entry.IsCrypted.ShouldBeTrue();
      entry.CompressionMethod.ShouldBe(expectedMethod);
      using var reader = new StreamReader(archive.GetInputStream(entry));
      reader.ReadToEnd().ShouldBe(content);
    }

    [Fact]
    public void CreateArchive_ShouldUseUtf8ForNewZipCryptoPasswords()
    {
      const string password = "テスト🔑";
      var file = new FileInfo(Path.Combine(_workspace.RootPath, "a.txt"));
      File.WriteAllText(file.FullName, "payload");
      var output = new FileInfo(Path.Combine(_workspace.RootPath, "out.zip"));

      _archiveService.CreateArchive(output, [new ArchiveSource(file, file.Name)], false, () => password, false);

      using var archive = new ZipFile(output.FullName, StringCodec.FromCodePage(65001)) { Password = password };
      using var reader = new StreamReader(archive.GetInputStream(archive[0]));
      reader.ReadToEnd().ShouldBe("payload");
    }

    [Fact]
    public void CreateArchive_ShouldKeepUnspecifiedEntriesAndReplaceMatchingEntry()
    {
      var output = Path.Combine(_workspace.RootPath, "output.zip");
      using (var zip = new ZipOutputStream(File.Create(output)))
      {
        zip.SetComment("original comment");
        WriteEntry(zip, "old.txt", "keep this");
        WriteEntry(zip, "empty/", "");
        WriteEntry(zip, "same.txt", "old content");
      }

      var same = Path.Combine(_workspace.RootPath, "same.txt");
      var added = Path.Combine(_workspace.RootPath, "new.txt");
      File.WriteAllText(same, "replacement");
      File.WriteAllText(added, "new content");

      var result = _archiveService.CreateArchive(
        new FileInfo(output),
        [new ArchiveSource(new FileInfo(same), "same.txt"), new ArchiveSource(new FileInfo(added), "new.txt")],
        recursePaths: false,
        getPassword: () => string.Empty,
        noDirEntries: true);

      result.AddedEntries.ShouldBe(["new.txt"]);
      result.UpdatedEntries.ShouldBe(["same.txt"]);
      var entries = ZipArchiveReader.GetEntries(output);
      entries.Select(entry => entry.Name).Order(StringComparer.Ordinal)
        .ShouldBe(["empty/", "new.txt", "old.txt", "same.txt"]);
      entries.Single(entry => entry.Name == "empty/").IsDirectory.ShouldBeTrue();
      entries.Single(entry => entry.Name == "old.txt").Content.ShouldBe("keep this");
      entries.Single(entry => entry.Name == "same.txt").Content.ShouldBe("replacement");
      entries.Single(entry => entry.Name == "new.txt").Content.ShouldBe("new content");
      using var archive = new ZipFile(output);
      archive.ZipFileComment.ShouldBe("original comment");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(256, false)]
    public void CreateArchive_ShouldKeepOriginalPasswordForUnspecifiedEncryptedEntry(int aesKeySize, bool infoZipStored)
    {
      var output = Path.Combine(_workspace.RootPath, "mixed-passwords.zip");
      using (var zip = new ZipOutputStream(File.Create(output)) { Password = "old-password" })
      {
        WriteEntry(zip, "secret.txt", "old secret", aesKeySize,
          infoZipStored ? CompressionMethod.Stored : CompressionMethod.Deflated);
      }

      if (infoZipStored)
      {
        // Info-ZIP can mark a Stored ZipCrypto entry as requiring only ZIP 1.0.
        var bytes = File.ReadAllBytes(output);
        var centralOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(bytes.Length - 6));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(centralOffset + 6), 10);
        File.WriteAllBytes(output, bytes);
      }

      var added = Path.Combine(_workspace.RootPath, "new.txt");
      File.WriteAllText(added, "new secret");

      _archiveService.CreateArchive(
        new FileInfo(output),
        [new ArchiveSource(new FileInfo(added), "new.txt")],
        recursePaths: false,
        getPassword: () => "new-password",
        noDirEntries: false);

      using var archive = new ZipFile(output);
      var oldEntry = archive.GetEntry("secret.txt");
      oldEntry.IsCrypted.ShouldBeTrue();
      oldEntry.AESKeySize.ShouldBe(aesKeySize);
      archive.Password = "old-password";
      using (var reader = new StreamReader(archive.GetInputStream(oldEntry)))
      {
        reader.ReadToEnd().ShouldBe("old secret");
      }

      var newEntry = archive.GetEntry("new.txt");
      newEntry.IsCrypted.ShouldBeTrue();
      archive.Password = "new-password";
      using var newReader = new StreamReader(archive.GetInputStream(newEntry));
      newReader.ReadToEnd().ShouldBe("new secret");
    }

    [Fact]
    public void CreateArchive_ShouldPreserveUnspecifiedDuplicateEntriesFromOlderArchives()
    {
      var output = Path.Combine(_workspace.RootPath, "legacy.zip");
      using (var zip = new ZipOutputStream(File.Create(output)))
      {
        WriteEntry(zip, "keep.txt", "first copy");
        WriteEntry(zip, "replace.txt", "previous content");
        WriteEntry(zip, "keep.txt", "second copy");
        WriteEntry(zip, "replace.txt", "another previous copy");
      }

      var replacement = Path.Combine(_workspace.RootPath, "replace.txt");
      File.WriteAllText(replacement, "replacement");

      _archiveService.CreateArchive(
        new FileInfo(output),
        [new ArchiveSource(new FileInfo(replacement), "replace.txt")],
        recursePaths: false,
        getPassword: () => string.Empty,
        noDirEntries: false);

      var entries = ZipArchiveReader.GetEntries(output);
      entries.Where(entry => entry.Name == "keep.txt").Select(entry => entry.Content)
        .ShouldBe(["first copy", "second copy"]);
      entries.Single(entry => entry.Name == "replace.txt").Content.ShouldBe("replacement");
    }

    [Fact]
    public void CreateArchive_ShouldThrow_WhenArchiveDirectoryDoesNotExist()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var archivePath = Path.Combine(_workspace.RootPath, "missing", "output.zip");

      var error = Should.Throw<Exception>(() =>
        _archiveService.CreateArchive(
          new FileInfo(archivePath),
          [new ArchiveSource(sourceDirectory, sourceDirectory.Name)],
          recursePaths: false,
          getPassword: () => string.Empty,
          noDirEntries: false));
      error.Message.ShouldContain("Cannot create output archive");
      File.Exists(archivePath).ShouldBeFalse();
    }

    [Fact]
    public void CreateArchive_ShouldThrowOutputError_WhenArchivePathIsAnExistingDirectory()
    {
      var sourceDirectory = _workspace.CreateSourceDirectory("source");
      var existingDirectory = _workspace.CreateSourceDirectory("existing_dir");

      var error = Should.Throw<ArchiveOperationException>(() =>
        _archiveService.CreateArchive(
          new FileInfo(existingDirectory.FullName),
          [new ArchiveSource(sourceDirectory, sourceDirectory.Name)],
          recursePaths: false,
          getPassword: () => string.Empty,
          noDirEntries: false));

      error.ExitCode.ShouldBe(ZipExitCode.OutputError);
      error.Message.ShouldContain("Cannot create output archive");
    }

    [Fact]
    public void CreateStreamArchive_ShouldCompressInputToDashEntryWithDataDescriptorOnNonSeekableOutput()
    {
      var inputBytes = Encoding.UTF8.GetBytes("hello filter mode\n");
      using var input = new MemoryStream(inputBytes);
      using var rawOutput = new MemoryStream();
      using var nonSeekableOutput = new NonSeekableStream(rawOutput);

      var beforeUtc = DateTime.UtcNow.AddSeconds(-2);
      _archiveService.CreateStreamArchive(input, nonSeekableOutput);
      var afterUtc = DateTime.UtcNow.AddSeconds(2);

      nonSeekableOutput.IsDisposed.ShouldBeFalse();
      nonSeekableOutput.FlushCount.ShouldBeGreaterThan(0);

      var zipBytes = rawOutput.ToArray();
      // Local file header signature (PK\x03\x04) and general purpose bit flag bit 3 (Data Descriptor = 0x0008).
      BinaryPrimitives.ReadUInt32LittleEndian(zipBytes.AsSpan(0, 4)).ShouldBe(0x04034B50u);
      var generalPurposeFlags = BinaryPrimitives.ReadUInt16LittleEndian(zipBytes.AsSpan(6, 2));
      (generalPurposeFlags & 0x0008).ShouldBe(0x0008);

      rawOutput.Position = 0;
      using var zipFile = new ZipFile(rawOutput);
      zipFile.Count.ShouldBe(1);
      var entry = zipFile[0];
      entry.Name.ShouldBe("-");
      entry.IsUnicodeText.ShouldBeFalse();
      entry.IsCrypted.ShouldBeFalse();
      entry.CompressionMethod.ShouldBe(CompressionMethod.Deflated);
      entry.Size.ShouldBe(inputBytes.Length);

      using var extra = new ZipExtraData(entry.ExtraData);
      var unixData = extra.GetData<ExtendedUnixData>();
      unixData.ShouldNotBeNull();
      unixData.ModificationTime.ShouldBeInRange(beforeUtc, afterUtc);

      using var entryStream = zipFile.GetInputStream(entry);
      using var extracted = new MemoryStream();
      entryStream.CopyTo(extracted);
      extracted.ToArray().ShouldBe(inputBytes);
    }

    [Fact]
    public void CreateStreamArchive_ShouldCreateValidEmptyEntryWhenInputIsEmpty()
    {
      using var input = new MemoryStream([]);
      using var rawOutput = new MemoryStream();
      using var nonSeekableOutput = new NonSeekableStream(rawOutput);

      _archiveService.CreateStreamArchive(input, nonSeekableOutput);

      rawOutput.Position = 0;
      using var zipFile = new ZipFile(rawOutput);
      zipFile.Count.ShouldBe(1);
      var entry = zipFile[0];
      entry.Name.ShouldBe("-");
      entry.Size.ShouldBe(0);

      using var entryStream = zipFile.GetInputStream(entry);
      using var extracted = new MemoryStream();
      entryStream.CopyTo(extracted);
      extracted.ToArray().ShouldBeEmpty();
    }

    [Fact]
    public void CreateStreamArchive_ShouldPreserveArbitraryBinaryBytes()
    {
      var binaryData = new byte[] { 0x00, 0x01, 0x0A, 0x0D, 0x0A, 0x7F, 0x80, 0xFE, 0xFF, 0x00 };
      using var input = new MemoryStream(binaryData);
      using var rawOutput = new MemoryStream();
      using var nonSeekableOutput = new NonSeekableStream(rawOutput);

      _archiveService.CreateStreamArchive(input, nonSeekableOutput);

      rawOutput.Position = 0;
      using var zipFile = new ZipFile(rawOutput);
      var entry = zipFile[0];
      entry.Name.ShouldBe("-");

      using var entryStream = zipFile.GetInputStream(entry);
      using var extracted = new MemoryStream();
      entryStream.CopyTo(extracted);
      extracted.ToArray().ShouldBe(binaryData);
    }

    [Fact]
    public void CreateStreamArchive_ShouldThrowReadErrorWhenInputFails()
    {
      using var input = new FailingStream(failOnRead: true, failOnWrite: false);
      using var output = new MemoryStream();

      var error = Should.Throw<ArchiveOperationException>(() =>
        _archiveService.CreateStreamArchive(input, output));

      error.ExitCode.ShouldBe(ZipExitCode.ReadError);
      error.Message.ShouldContain("Cannot read standard input");
    }

    [Fact]
    public void CreateStreamArchive_ShouldThrowWriteErrorWhenOutputFails()
    {
      using var input = new MemoryStream(Encoding.UTF8.GetBytes("hello"));
      using var output = new FailingStream(failOnRead: false, failOnWrite: true);

      var error = Should.Throw<ArchiveOperationException>(() =>
        _archiveService.CreateStreamArchive(input, output));

      error.ExitCode.ShouldBe(ZipExitCode.WriteError);
      error.Message.ShouldContain("Cannot write ZIP archive to standard output");
    }

    public void Dispose()
    {
      _workspace.Dispose();
    }

    private static void WriteEntry(
      ZipOutputStream zip,
      string name,
      string content,
      int aesKeySize = 0,
      CompressionMethod method = CompressionMethod.Deflated)
    {
      var bytes = Encoding.UTF8.GetBytes(content);
      zip.PutNextEntry(new ZipEntry(name) { Size = bytes.Length, AESKeySize = aesKeySize, CompressionMethod = method });
      zip.Write(bytes, 0, bytes.Length);
      zip.CloseEntry();
    }
  }
}
