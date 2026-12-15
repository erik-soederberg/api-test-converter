using ApiTestConverter.Core.Generation;

namespace ApiTestConverter.Tests.Generation;

public class CSharpNamesTests
{
    [Theory]
    [InlineData("Get ticket by id", "Get_ticket_by_id")]
    [InlineData("List comments for ticket 1", "List_comments_for_ticket_1")]
    [InlineData("list (all) users!", "List_all_users")]
    [InlineData("Hämta ärende", "Hämta_ärende")]
    public void Method_name_is_sentence_style_with_underscores(string requestName, string expected)
    {
        Assert.Equal(expected, CSharpNames.MethodName(requestName));
    }

    [Fact]
    public void Method_name_that_starts_with_a_digit_gets_an_underscore()
    {
        Assert.Equal("_200_OK", CSharpNames.MethodName("200 OK"));
    }

    [Fact]
    public void Method_name_that_would_be_a_keyword_is_capitalized()
    {
        Assert.Equal("Class", CSharpNames.MethodName("class"));
    }

    [Fact]
    public void Method_name_without_letters_falls_back_to_Request()
    {
        Assert.Equal("Request", CSharpNames.MethodName(" -- "));
    }

    [Theory]
    [InlineData("Tickets", "TicketsTests")]
    [InlineData("user admin", "UserAdminTests")]
    [InlineData("Users/Admin api", "Users_AdminApiTests")]
    [InlineData("", "GroupTests")]
    public void Class_name_is_pascal_case_with_Tests_suffix(string groupName, string expected)
    {
        Assert.Equal(expected, CSharpNames.ClassName(groupName));
    }

    [Fact]
    public void Project_name_is_pascal_case()
    {
        Assert.Equal("ApiTestConverterDemoTickets", CSharpNames.ProjectName("ApiTestConverter Demo - Tickets"));
    }

    [Fact]
    public void Unique_adds_a_number_when_the_name_is_taken()
    {
        var taken = new HashSet<string>();

        Assert.Equal("Get_user", CSharpNames.Unique("Get_user", taken));
        Assert.Equal("Get_user_2", CSharpNames.Unique("Get_user", taken));
        Assert.Equal("Get_user_3", CSharpNames.Unique("Get_user", taken));
    }
}
