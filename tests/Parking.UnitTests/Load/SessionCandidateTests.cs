using Parking.LoadTests;

namespace Parking.UnitTests.Load;

public sealed class SessionCandidateTests
{
    [Fact]
    public void Read_LinesOfThreeIds_KeepsTheOrderOfTheFile()
    {
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(file, [$"{ids[0]}\t{ids[1]}\t{ids[2]}", string.Empty, $"{ids[3]}\t{ids[4]}\t{ids[5]}"]);

            var read = SessionCandidate.Read(new FileInfo(file));

            Assert.Equal([new SessionCandidate(ids[0], ids[1], ids[2]), new SessionCandidate(ids[3], ids[4], ids[5])], read);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Read_LineWithTwoIds_Throws()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(file, [$"{Guid.NewGuid()}\t{Guid.NewGuid()}"]);

            Assert.Throws<InvalidDataException>(() => SessionCandidate.Read(new FileInfo(file)));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
