// SPDX-License-Identifier: MIT
// Copyright (c) 2025-2026 Val Melamed

namespace vm2.Tests.Linq.Expressions.Serialization.Xml;

// The schema set is static: these tests share the collection of the other tests that change it, so they never run in parallel
// with them.
[Collection(nameof(SchemaMutatingTests))]
public class XmlOptionsSchemaTests(XmlTestsFixture fixture) : IClassFixture<XmlTestsFixture>
{
    const string MissingFile = "does-not-exist.xsd";

    void AddAllSchemas()
        => XmlOptions.AddSchemas(
            new Dictionary<string, string?> {
                [XmlOptions.Ser] = Path.Combine(fixture.SchemasPath, "Microsoft.Serialization.xsd"),
                [XmlOptions.Dcs] = Path.Combine(fixture.SchemasPath, "DataContract.xsd"),
                [XmlOptions.Exs] = Path.Combine(fixture.SchemasPath, "Linq.Expressions.Serialization.xsd"),
            });

    [Fact]
    public void AddSchemas_WhenNamespaceIsAlreadyRegistered_ShouldNotOpenTheFile()
    {
        AddAllSchemas();

        var add = () => XmlOptions.AddSchemas(
                            new Dictionary<string, string?> {
                                [XmlOptions.Exs] = Path.Combine(fixture.SchemasPath, MissingFile),
                            });

        add.Should().NotThrow();
        new XmlOptions().HasExpressionSchema.Should().BeTrue();
    }

    [Fact]
    public void AddSchemas_WhenNamespaceIsNew_ShouldOpenTheFile()
    {
        AddAllSchemas();

        var add = () => XmlOptions.AddSchemas(
                            new Dictionary<string, string?> {
                                ["urn:schemas-vm-com:not-registered"] = Path.Combine(fixture.SchemasPath, MissingFile),
                            });

        add.Should().Throw<IOException>();
        new XmlOptions().HasExpressionSchema.Should().BeTrue();
    }

    [Fact]
    public void ReplaceSchemas_WhenNamespaceIsAlreadyRegistered_ShouldReloadTheFile()
    {
        AddAllSchemas();

        var replace = () => XmlOptions.ReplaceSchemas(
                                new Dictionary<string, string?> {
                                    [XmlOptions.Exs] = Path.Combine(fixture.SchemasPath, MissingFile),
                                });

        replace.Should().Throw<IOException>();
        new XmlOptions().HasExpressionSchema.Should().BeTrue();     // a failed replacement publishes nothing
    }
}
