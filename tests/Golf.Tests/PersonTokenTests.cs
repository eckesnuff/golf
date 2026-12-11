using System.Buffers.Text;
using System.Text;
using backend.MinGolf;

namespace Golf.Tests;

public class PersonTokenTests
{
    private static string Jwt(string claimsJson) =>
        "header." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(claimsJson)) + ".signature";

    [Fact]
    public void Reads_first_and_last_name_and_gender()
    {
        var token = PersonToken.Read(Jwt("""{ "firstName": "ERIK", "lastName": "hammarström", "gender": "Male" }"""));

        Assert.Equal(new PersonToken("Male", "Erik", "Hammarström"), token);
    }

    [Fact]
    public void Splits_a_full_name_when_there_are_no_separate_claims()
    {
        var token = PersonToken.Read(Jwt("""{ "name": "anna-carin von otter" }"""));

        Assert.Equal("Anna-Carin", token.FirstName);
        Assert.Equal("Von Otter", token.LastName);
    }

    [Fact]
    public void A_broken_token_gives_no_name() =>
        Assert.Equal(new PersonToken("", null, null), PersonToken.Read("inte en jwt"));

    [Fact]
    public void Golf_id_is_normalized_and_the_legacy_id_is_unchanged()
    {
        Assert.Equal("800101-001", GolfId.Normalize("800101001"));
        Assert.Null(GolfId.Normalize("80010-001"));
        // Samma id som de gamla dokumenten fick: md5("800101-001" + salt) i hex, framräknat med md5sum.
        Assert.Equal("fbdd12abdbd961c0040a368aaf4a0c67", GolfId.LegacyId("800101-001", "salt"));
    }
}
