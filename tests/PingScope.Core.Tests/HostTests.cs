using PingScope.Core;

namespace PingScope.Core.Tests;

public class HostListParserTests
{
    [Fact]
    public void Parses_newline_separated_hosts()
    {
        var result = HostListParser.Parse("edge.example\ncore.example\n");
        Assert.Equal(new[] { "edge.example", "core.example" }, result.Hosts);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Parses_commas_semicolons_and_whitespace()
    {
        var result = HostListParser.Parse("a.example, b.example;c.example\nd.example\te.example");
        Assert.Equal(new[] { "a.example", "b.example", "c.example", "d.example", "e.example" }, result.Hosts);
    }

    [Fact]
    public void Skips_comments_blanks_and_duplicates()
    {
        var result = HostListParser.Parse("# comment\n\nExample.COM\nexample.com\n// note\n");
        Assert.Equal(new[] { "Example.COM" }, result.Hosts);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Strips_trailing_dot_brackets_and_ports()
    {
        var result = HostListParser.Parse("example.com.\n[2001:db8::1]\n192.0.2.10:443\n[2001:db8::2]:853");
        Assert.Equal(new[] { "example.com", "2001:db8::1", "192.0.2.10", "2001:db8::2" }, result.Hosts);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Accepts_ipv4_ipv6_and_underscore_labels()
    {
        var result = HostListParser.Parse("10.1.2.3\ndc_01.ad.example\nlocalhost");
        Assert.Equal(new[] { "10.1.2.3", "dc_01.ad.example", "localhost" }, result.Hosts);
    }

    [Fact]
    public void Rejects_loose_ipv4_urls_and_bad_labels()
    {
        var result = HostListParser.Parse("1.2.3\n01.2.3.4\nhttps://example.com\nuser@example.com\n-bad.example\n");
        Assert.Empty(result.Hosts);
        Assert.Equal(5, result.Errors.Count);
    }

    [Fact]
    public void Keeps_valid_hosts_when_a_token_is_invalid()
    {
        var result = HostListParser.Parse("good.example, not a host, other.example");
        Assert.Equal(new[] { "good.example", "other.example" }, result.Hosts);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void Parses_csv_with_a_host_column()
    {
        var text = "role,host,port\nweb,www.example,443\ndb,db.example,1433\n";
        var result = HostListParser.ParseFile("list.csv", text);
        Assert.Equal(new[] { "www.example", "db.example" }, result.Hosts);
    }

    [Fact]
    public void Parses_csv_without_header_from_the_first_column()
    {
        var result = HostListParser.ParseFile("list.csv", "www.example,web\ndb.example,db\n");
        Assert.Equal(new[] { "www.example", "db.example" }, result.Hosts);
    }

    [Fact]
    public void Parses_header_only_word_when_another_row_exists()
    {
        var result = HostListParser.ParseFile("list.csv", "host\nexample.com\n");
        Assert.Equal(new[] { "example.com" }, result.Hosts);
    }

    [Fact]
    public void Respects_quoted_csv_fields()
    {
        var result = HostListParser.ParseFile("list.csv", "host,note\n\"edge.example\",\"hello, world\"\n");
        Assert.Equal(new[] { "edge.example" }, result.Hosts);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Treats_a_pasted_header_csv_as_a_table()
    {
        var result = HostListParser.Parse("host,note\na.example,web\nb.example,db");
        Assert.Equal(new[] { "a.example", "b.example" }, result.Hosts);
    }

    [Fact]
    public void Parses_a_text_file_line_by_line()
    {
        var result = HostListParser.ParseFile("hosts.txt", "# core\nrouter.example\n");
        Assert.Equal(new[] { "router.example" }, result.Hosts);
    }

    [Fact]
    public void Empty_input_has_no_hosts_and_no_errors()
    {
        var result = HostListParser.Parse("  \n# only\n");
        Assert.Empty(result.Hosts);
        Assert.Empty(result.Errors);
    }
}

public class HostListFileTests
{
    [Fact]
    public void Round_trips_json()
    {
        var json = HostListFile.Serialize(new HostListDocument("site-a", new[] { "a.example", "b.example" }));
        var document = HostListFile.Deserialize(json);
        Assert.Equal("site-a", document.Name);
        Assert.Equal(new[] { "a.example", "b.example" }, document.Hosts);
        Assert.Contains("\"version\": 1", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Reads_case_insensitive_hosts_and_defaults_the_name()
    {
        var document = HostListFile.Deserialize("{\"HOSTS\":[\"a.example\"]}");
        Assert.Equal("hosts", document.Name);
        Assert.Equal(new[] { "a.example" }, document.Hosts);
    }

    [Fact]
    public void Rejects_empty_and_invalid_json()
    {
        Assert.Throws<FormatException>(() => HostListFile.Deserialize("  "));
        Assert.Throws<FormatException>(() => HostListFile.Deserialize("{"));
    }

    [Fact]
    public void Rejects_json_without_a_hosts_array()
    {
        var error = Assert.Throws<FormatException>(() => HostListFile.Deserialize("{\"name\":\"x\"}"));
        Assert.Contains("hosts", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParseFile_loads_json_and_normalizes_hosts()
    {
        var result = HostListParser.ParseFile("list.json", "{\"name\":\"lab\",\"hosts\":[\"Example.com.\",\"bad host\"]}");
        Assert.Equal(new[] { "Example.com" }, result.Hosts);
        Assert.Single(result.Errors);
    }
}
