using AwesomeAssertions;
using SkyEditor.CtrToolkit.Ctr;
using SkyEditor.IO.FileSystem;
using SkyEditor.Utilities.AsyncFor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace SkyEditor.CtrToolkit.Tests
{
    public class ProcessingProgressedTokenTests
    {
        [Fact]
        public void InheritsProgressReportToken()
        {
            var token = new ProcessingProgressedToken();
            token.Should().BeAssignableTo<ProgressReportToken>();
        }

        [Fact]
        public void UpdatesProgressAndEventsWhenFileCountsChange()
        {
            var token = new ProcessingProgressedToken();
            var fileCountChangedCount = 0;
            var progressChangedCount = 0;

            token.FileCountChanged += (_, _) => fileCountChangedCount++;
            token.ProgressChanged += (_, _) => progressChangedCount++;

            token.TotalFileCount = 4;
            token.IsIndeterminate.Should().BeFalse();
            token.Progress.Should().Be(0f);

            token.IncrementProcessedFileCount();
            token.ProcessedFileCount.Should().Be(1);
            token.Progress.Should().BeApproximately(0.25f, 0.0001f);

            token.ProcessedFileCount = 4;
            token.Progress.Should().BeApproximately(1.0f, 0.0001f);

            fileCountChangedCount.Should().Be(3);
            progressChangedCount.Should().BeGreaterThanOrEqualTo(3);
        }

        [Fact]
        public void HandlesZeroTotalFileCountWithoutNaN()
        {
            var token = new ProcessingProgressedToken();
            token.TotalFileCount = 4;
            token.ProcessedFileCount = 2;
            token.TotalFileCount = 0;

            token.IsIndeterminate.Should().BeTrue();
            token.Progress.Should().Be(0f);
            float.IsNaN(token.Progress).Should().BeFalse();
        }

        [Fact]
        public async Task RomFsBuildReportsMonotonicProgress()
        {
            var fs = new InMemoryFileSystem();
            fs.CreateDirectory("/RomFS");
            fs.WriteAllBytes("/RomFS/file1.bin", new byte[0x2000]);
            fs.WriteAllBytes("/RomFS/file2.bin", new byte[0x3000]);

            var token = new ProcessingProgressedToken();
            var reported = new List<float>();
            token.ProgressChanged += (_, _) =>
            {
                if (!token.IsIndeterminate)
                {
                    reported.Add(token.Progress);
                }
            };

            using var romFs = await RomFs.Build("/RomFS", fs, token);

            reported.Should().NotBeEmpty();
            for (int i = 1; i < reported.Count; i++)
            {
                reported[i].Should().BeGreaterThanOrEqualTo(reported[i - 1]);
            }
            token.Progress.Should().BeApproximately(1.0f, 0.0001f);
        }
    }
}
