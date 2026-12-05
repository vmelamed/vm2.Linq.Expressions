// SPDX-License-Identifier: MIT
// Copyright (c) 2025-2026 Val Melamed

namespace vm2.Linq.Expressions.Serialization.Json;

#if !NEWTONSOFT_SCHEMA
using global::Json.Schema;
#else
using System.Text;

using global::Newtonsoft.Json.Linq;
using global::Newtonsoft.Json.Schema;
#endif

/// <summary>
/// Class JsonOptions holds options that control certain aspects of the transformations to/from LINQ expressions from/to
/// JSON documents. Consider caching this object.
/// </summary>
public partial class JsonOptions : DocumentOptions
{
    /// <summary>
    /// The expression transformation JSON schemaUri
    /// </summary>
    public const string Exs = "urn:schemas-vm-com:Linq-Expressions-Serialization-Json";

    static readonly JsonStringEnumConverter _jsonStringEnumConverter = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonOptions"/> class. The schema must be subsequently loaded with
    /// <see cref="LoadSchema(string)"/>.
    /// </summary>
    public JsonOptions()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonOptions"/> class.
    /// </summary>
    public JsonOptions(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        LoadSchema(filePath);
    }

    /// <summary>
    /// Determines whether the expressions schemaUri <see cref="JsonOptions.Exs"/> was added.
    /// </summary>
    /// <returns><c>true</c> if [has expressions schemaUri] [the specified options]; otherwise, <c>false</c>.</returns>
    public override bool HasExpressionSchema => _schema is not null;

    /// <summary>
    /// Get or sets a value that indicates whether an extra comma at the end of a list of JSON values in an object or
    /// array is allowed (and ignored) within the JSON payload being deserialized.
    /// </summary>
    /// <value>The allow trailing commas.</value>
    public bool AllowTrailingCommas { get; set => field = Change(field, value); }

    /// <summary>
    /// Creates the json serializer options object appropriate for the JsonTransform.
    /// </summary>
    /// <returns>System.Text.Json.JsonSerializerOptions.</returns>
    public JsonSerializerOptions JsonSerializerOptions
        => field is not null && !Changed
                ? field
                : (field = new() {
                    AllowTrailingCommas = AllowTrailingCommas,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                    Converters = { _jsonStringEnumConverter },
                    MaxDepth = 1000,
                    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals | JsonNumberHandling.AllowReadingFromString,
                    PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    ReferenceHandler = ReferenceHandler.Preserve,
                    UnknownTypeHandling = JsonUnknownTypeHandling.JsonNode,
                    UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
                    TypeInfoResolver = null,
                    WriteIndented = Indent,
                });

    /// <summary>
    /// Gets the json node options.
    /// </summary>
    public static JsonNodeOptions JsonNodeOptions { get; } = new() {
        PropertyNameCaseInsensitive = false
    };

    /// <summary>
    /// Gets the json writer options based on these options
    /// </summary>
    /// <value>The json writer options.</value>
    public JsonWriterOptions JsonWriterOptions => new() {
        Indented = Indent,
        SkipValidation = false,
    };

    /// <summary>
    /// Gets the json document options.
    /// </summary>
    public static JsonDocumentOptions JsonDocumentOptions { get; } = new() {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 1000
    };

#if !NEWTONSOFT_SCHEMA
    volatile JsonSchema? _schema;
    static readonly Lock _registryLock = new();   // serializes writes to SchemaRegistry.Global; readers take no lock

    static readonly EvaluationOptions _evaluationOptions = new() {
        OutputFormat            = OutputFormat.Hierarchical,
        RequireFormatValidation = true,
    };

    /// <summary>
    /// Loads the schema from the specified file.
    /// </summary>
    /// <param name="schemaFilePath">The location of the schema file.</param>
    public void LoadSchema(string schemaFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaFilePath);

        var exs = new Uri(Exs);
        var schemaText = File.ReadAllText(schemaFilePath);
        JsonElement root;

        using (var doc = JsonDocument.Parse(schemaText))
        {
            if (!doc.RootElement.TryGetProperty("$id", out var idElement) ||
                idElement.ValueKind != JsonValueKind.String ||
                idElement.GetString() != Exs)
                throw new ArgumentException($"The specified file path does not define the expected schema \"{Exs}\".", nameof(schemaFilePath));

            root = doc.RootElement.Clone();
        }

        JsonSchema? schema;

        lock (_registryLock)
            schema = SchemaRegistry.Global.Get(exs) as JsonSchema ?? JsonSchema.Build(root);

        _schema = schema;
    }

    /// <summary>
    /// Evaluates the specified JSON string against the schema (by default the expressions schema).
    /// </summary>
    /// <param name="json">The JSON text to validate.</param>
    /// <returns>Json.Schema.EvaluationResults.</returns>
    public void Validate(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        if (!MustValidate)
            return;

        using var doc = JsonDocument.Parse(json);
        Validate(doc.RootElement);
    }

    /// <summary>
    /// Evaluates the specified JsonNode against the schema (by default the expressions schema).
    /// </summary>
    /// <param name="node">The JsonNode.</param>
    /// <returns>Json.Schema.EvaluationResults.</returns>
    public void Validate(JsonNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (!MustValidate)
            return;

        // JsonSchema.Net v9 requires JsonElement, not JsonNode
        using var doc = JsonDocument.Parse(node.ToJsonString());
        Validate(doc.RootElement);
    }

    /// <summary>
    /// Evaluates the specified JsonElement against the schema (by default the expressions schema).
    /// </summary>
    /// <param name="element">The JsonElement.</param>
    /// <returns>Json.Schema.EvaluationResults.</returns>
    public void Validate(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            throw new ArgumentException("The JSON element is undefined (default).", nameof(element));

        if (!MustValidate)
            return;

        var schema = _schema ?? throw new InvalidOperationException("The schema is not loaded. Use JsonOptions.LoadSchema.");
        var results = schema.Evaluate(element, _evaluationOptions);

        if (results.IsValid)
            return;

        using var writer = new StringWriter();

        writer.WriteLine($"The validation of the JSON/YAML against the schema \"{Exs}\" failed:\n");
        WriteResults(writer, results, 1);
        writer.Flush();

        throw new SchemaValidationErrorsException(writer.ToString());
    }

    static void WriteResults(TextWriter writer, EvaluationResults results, int indent)
    {
        if (results.Errors is { Count: > 0 })
            foreach (var (k, v) in results.Errors)
                writer.WriteLine($"{new string(' ', indent * 2)}{k}: {v} ({results.InstanceLocation})");

        if (results.Details is { Count: > 0 })
            foreach (var nestedResults in results.Details)
                WriteResults(writer, nestedResults, indent + 1);
    }

#else
    volatile JSchema? _schema;

    /// <summary>
    /// Loads the schema from the specified URL.
    /// </summary>
    /// <param name="schemaFilePath">The location of the schema file.</param>
    public void LoadSchema(string schemaFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaFilePath);

        string schemaText;

        using (var file = File.OpenText(schemaFilePath))
            schemaText = file.ReadToEnd();

        _schema = JSchema.Parse(schemaText);
    }

    /// <summary>
    /// Evaluates the specified jsonNode against the schema (by default the expressions schema).
    /// </summary>
    /// <param name="node">The JSON node.</param>
    /// <returns>Json.Schema.EvaluationResults.</returns>
    public void Validate(JsonNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (!MustValidate)
            return;

        string json;
        using (var stream = new MemoryStream())
        using (var writer = new Utf8JsonWriter(
                                    stream,
                                    new JsonWriterOptions() {
                                        Indented = Indent,
                                        SkipValidation = false,
                                    }))
        {
            node.WriteTo(writer);
            writer.Flush();

            json = Encoding.UTF8.GetString(new ArraySegment<byte>(stream.GetBuffer(), 0, (int)stream.Position));
        }

        Validate(json);
    }

    /// <summary>
    /// Evaluates the specified jsonNode against the schema (by default the expressions schema).
    /// </summary>
    /// <param name="json">The JSON string.</param>
    /// <returns>Json.Schema.EvaluationResults.</returns>
    public void Validate(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        if (!MustValidate)
            return;

        var schema = _schema ?? throw new InvalidOperationException("The schema is not loaded. Use JsonOptions.LoadSchema.");

        JObject
            .Parse(json)
            .IsValid(schema, out IList<string>? messages)
            ;
        if (messages.Count > 0)
            throw new SchemaValidationErrorsException($"The validation of the JSON/YAML against the schema \"{Exs}\" failed:\n  {string.Join("\n  ", messages)}\n");
    }
#endif

    /// <summary>
    /// Builds a JSON comment object with the specified comment text if comments are enabled.
    /// </summary>
    /// <param name="comment">The comment.</param>
    /// <returns>The comment object System.Nullable&lt;XComment&gt;.</returns>
    internal JElement? Comment(string comment)
        => AddComments ? new JElement(vm2.Linq.Expressions.Serialization.Vocabulary.Comment, comment) : null;

    /// <summary>
    /// Builds an JSON comment object with the text of the expression if comments are enabled.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <returns>System.Nullable&lt;XComment&gt;.</returns>
    internal JElement? Comment(Expression expression)
        => Comment($" {expression} ");

    /// <summary>
    /// Adds the expression comment to the specified JSON container if comments are enabled.
    /// </summary>
    /// <param name="parent">The parent.</param>
    /// <param name="expression">The expression.</param>
    internal void AddComment(JsonObject parent, Expression expression)
        => parent.Add(AddComments ? new JElement(vm2.Linq.Expressions.Serialization.Vocabulary.Comment, $" {expression} ") : null);

    /// <summary>
    /// Adds the comment to the specified JSON container if comments are enabled.
    /// </summary>
    /// <param name="parent">The parent.</param>
    /// <param name="comment">The comment.</param>
    internal void AddComment(JElement parent, string comment)
        => parent.Add(Comment($" {comment} "));

    /// <summary>
    /// Adds the expression comment to the specified JSON container if comments are enabled.
    /// </summary>
    /// <param name="parent">The parent.</param>
    /// <param name="expression">The expression.</param>
    internal void AddComment(JElement parent, Expression expression)
        => parent.Add(AddComments ? Comment($" {expression} ") : null);

    /// <summary>
    /// Creates a comment with the human readable name of the <paramref name="type" /> if comments are enabled.
    /// The type must be non-basic type.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The comment as System.Nullable&lt;XComment&gt;.</returns>
    internal JElement? TypeComment(Type type)
    => AddComments &&
       TypeNames != TypeNameConventions.AssemblyQualifiedName &&
       (!type.IsBasicType() && type != typeof(object) || type.IsEnum)
                ? Comment($" {Transform.TypeName(type, TypeNames)} ")
                : null;
}
