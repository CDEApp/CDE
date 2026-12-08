using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using cdeLib;
using cdeLib.Duplicates;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Hashing;
using cdeLib.Infrastructure;
using cdeLib.Infrastructure.Config;
using NSubstitute;
using NUnit.Framework;
using EFlags = cdeLib.Entities.Flags;
using ILogger = cdeLib.Infrastructure.ILogger;

namespace cdeLibTest.Columnar;

[TestFixture]
public class SymlinkedCatalogTests
{
    [Test]
    public async Task Hashing_a_catalog_opened_through_a_symlink_saves_its_hashes()
    {
        var dir = Directory.CreateTempSubdirectory("cde-symlink").FullName;
        try
        {
            var data = Path.Combine(dir, "data");
            Directory.CreateDirectory(data);
            File.WriteAllBytes(Path.Combine(data, "one.bin"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(data, "two.bin"), new byte[4096]);
            var config = Substitute.For<IConfiguration>();
            config.ProgressUpdateInterval.Returns(100);
            config.HashFirstPassSize.Returns(1024);
            config.DegreesOfParallelism.Returns(1);
            config.Config.Returns(new AppConfigurationSection { Display = new DisplaySection { ConsoleLogToSeq = true } });
            var root = new RootEntry(config);
            root.PopulateRoot(data);
            var real = Path.Combine(dir, "store", "data.cdex");
            Directory.CreateDirectory(Path.GetDirectoryName(real)!);
            ColumnarFormat.Write(root, real);
            var link = Path.Combine(dir, "data.cdex");
            try
            {
                File.CreateSymbolicLink(link, real);
            }
            catch (System.Exception ex) when (ex is IOException or System.UnauthorizedAccessException)
            {
                Assert.Ignore($"symbolic links are not allowed here: {ex.Message}");
            }
            var duplication = new Duplication(Substitute.For<ILogger>(), config, Substitute.For<IApplicationDiagnostics>(),
                new OperationCancellation());

            await ColumnarCatalogHashing.HashAndSave(duplication, new List<string> { link }, null);

            using var fresh = new ColumnarCatalogReader(link);
            var i = Enumerable.Range(1, fresh.Count - 1).Single(n => fresh.Name(n) == "one.bin");
            Assert.That(fresh.Flags(i) & EFlags.HashDone, Is.EqualTo(EFlags.HashDone));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
