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
    public void Golf_id_is_normalized()
    {
        Assert.Equal("800101-001", GolfId.Normalize("800101001"));
        Assert.Null(GolfId.Normalize("80010-001"));
    }
}
