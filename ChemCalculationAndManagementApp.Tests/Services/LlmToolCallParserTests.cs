using System;
using System.Collections.Generic;
using System.Linq;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using ChemCalculationAndManagementApp.Services.Llm.Agent.Tools;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// Covers the boundary where model output becomes an executable call.
    ///
    /// These are the tests that matter most for a small on-device model: the grammar is supposed
    /// to make malformed calls impossible, but the grammar is absent on the cloud path, absent
    /// when a schema fails to parse, and the user can switch backends at any time. Every one of
    /// those paths arrives at the parser, so the parser has to hold on its own.
    /// </summary>
    public class LlmToolCallParserTests
    {
        private static readonly LlmToolRegistry Registry = new(new ILlmTool[]
        {
            new SearchOrganizerTool(new StubOrganizerStore()),
            new SetBookProgressTool(new StubOrganizerStore())
        });

        [Fact]
        public void Parse_AcceptsAWellFormedCall()
        {
            var result = LlmToolCallParser.Parse(
                """{"name":"search_organizer","arguments":{"query":"dune","kind":"book"}}""",
                Registry);

            result.Invocation.Should().NotBeNull();
            result.Invocation!.Name.Should().Be("search_organizer");
            result.Invocation.GetString("query").Should().Be("dune");
            result.Error.Should().BeNull();
        }

        [Fact]
        public void Parse_ExtractsJsonFromSurroundingProse()
        {
            // The cloud path has no grammar and reliably wraps JSON in chatter or a code fence.
            var result = LlmToolCallParser.Parse(
                "Sure! Here you go:\n```json\n{\"name\":\"search_organizer\","
                + "\"arguments\":{\"query\":\"dune\",\"kind\":\"any\"}}\n```",
                Registry);

            result.Invocation.Should().NotBeNull();
            result.Invocation!.GetString("query").Should().Be("dune");
        }

        [Fact]
        public void Parse_HandlesBracesInsideStringValues()
        {
            // Naive brace matching or a regex would truncate this at the first "}".
            var result = LlmToolCallParser.Parse(
                """{"name":"search_organizer","arguments":{"query":"notes {draft}","kind":"any"}}""",
                Registry);

            result.Invocation.Should().NotBeNull();
            result.Invocation!.GetString("query").Should().Be("notes {draft}");
        }

        [Fact]
        public void Parse_ReportsUnknownToolWithTheAvailableList()
        {
            var result = LlmToolCallParser.Parse(
                """{"name":"delete_everything","arguments":{}}""",
                Registry);

            result.Invocation.Should().BeNull();
            result.Error.Should().Contain("delete_everything");
            result.Error.Should().Contain("search_organizer");
        }

        [Fact]
        public void Parse_RejectsMissingRequiredArgument()
        {
            var result = LlmToolCallParser.Parse(
                """{"name":"search_organizer","arguments":{"query":"dune"}}""",
                Registry);

            result.Invocation.Should().BeNull();
            result.Error.Should().Contain("kind");
        }

        [Fact]
        public void Parse_RejectsValueOutsideTheEnum()
        {
            var result = LlmToolCallParser.Parse(
                """{"name":"search_organizer","arguments":{"query":"dune","kind":"spaceship"}}""",
                Registry);

            result.Invocation.Should().BeNull();
            result.Error.Should().Contain("must be one of");
        }

        [Fact]
        public void Parse_RejectsNonIntegerPage()
        {
            var result = LlmToolCallParser.Parse(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":"lots","total_pages":412}}""",
                Registry);

            result.Invocation.Should().BeNull();
            result.Error.Should().Contain("page");
        }

        [Fact]
        public void GetInt_CoercesNumericString()
        {
            // Small models routinely quote numbers. Rejecting this would cost a whole extra round
            // trip to fix something mechanically obvious.
            var result = LlmToolCallParser.Parse(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":"120","total_pages":412}}""",
                Registry);

            result.Invocation.Should().NotBeNull();
            result.Invocation!.GetInt("page").Should().Be(120);
        }

        [Fact]
        public void Parse_TreatsTheNoneAlternativeAsNoCall()
        {
            var result = LlmToolCallParser.Parse(
                """{"name":"none","arguments":{}}""",
                Registry);

            result.IsNoTool.Should().BeTrue();
            result.Invocation.Should().BeNull();
            result.Error.Should().BeNull();
        }

        [Fact]
        public void Parse_ReportsMissingJsonRatherThanThrowing()
        {
            var result = LlmToolCallParser.Parse("I am not sure what you mean.", Registry);

            result.Invocation.Should().BeNull();
            result.Error.Should().Contain("no JSON object");
        }

        [Fact]
        public void Parse_ReportsMalformedJsonRatherThanThrowing()
        {
            var result = LlmToolCallParser.Parse("""{"name":"search_organizer",,}""", Registry);

            result.Invocation.Should().BeNull();
            result.Error.Should().Contain("Malformed JSON");
        }

        [Fact]
        public void Parse_RejectsNullRegistryExplicitly()
        {
            var act = () => LlmToolCallParser.Parse("{}", null!);
            act.Should().Throw<ArgumentNullException>();
        }
    }

    public class ToolCallGrammarTests
    {
        private static readonly LlmToolDefinition[] Tools =
        [
            new()
            {
                Name = "search_organizer",
                Description = "Search records.",
                ParametersJsonSchema = """
                {"type":"object","properties":{
                  "query":{"type":"string"},
                  "kind":{"type":"string","enum":["any","book"]}},
                 "required":["query","kind"]}
                """
            }
        ];

        [Fact]
        public void BuildForToolCall_EmitsOneAlternativePerTool()
        {
            var gbnf = ToolCallGrammar.BuildForToolCall(Tools);

            gbnf.Should().NotBeNull();
            gbnf.Should().Contain("root ::= call-0");
            gbnf.Should().Contain("call-0 ::=");
        }

        [Fact]
        public void BuildForToolCall_AddsTheNoneAlternativeWhenAllowed()
        {
            var gbnf = ToolCallGrammar.BuildForToolCall(Tools, allowNone: true);

            gbnf.Should().Contain("call-none");
            gbnf.Should().Contain(ToolCallGrammar.NoToolName);
        }

        [Fact]
        public void BuildForToolCall_OmitsTheNoneAlternativeByDefault()
        {
            var gbnf = ToolCallGrammar.BuildForToolCall(Tools);

            gbnf.Should().NotContain("call-none");
        }

        [Fact]
        public void BuildForToolCall_EscapesQuotesInLiterals()
        {
            var gbnf = ToolCallGrammar.BuildForToolCall(Tools);

            // The embedded JSON quotes must arrive escaped, or the grammar is malformed and llama.cpp
            // rejects it at load time.
            gbnf.Should().Contain("\\\"name\\\"");
            gbnf.Should().NotContain("\"\"name\"\"");
        }

        [Fact]
        public void BuildForToolCall_RequiresEnumValuesToCarryTheirJsonQuotes()
        {
            var gbnf = ToolCallGrammar.BuildForToolCall(Tools);

            // In GBNF, `"any"` is a literal matching the characters a-n-y -- it is NOT a quoted JSON
            // string. The grammar must therefore contain the *escaped* form, which is what makes the
            // model emit `"kind":"any"` rather than the invalid `"kind":any`.
            //
            // This assertion is the regression test for a real defect: the previous assertion was
            // `Contain("\"any\" | \"book\"")`, which matched the bare form and so pinned the bug in
            // place for as long as it existed. Measured on device 2026-09-29: the model produced
            // `{"name":"search_organizer","arguments":{"query":"books","kind":any}}` and the parser
            // rejected it at byte 63, because the grammar had told it to.
            gbnf.Should().Contain("\\\"any\\\"");
            gbnf.Should().Contain("\\\"book\\\"");
        }

        [Fact]
        public void BuildForToolCall_KeepsEnumAlternativesInsideTheirParameter()
        {
            var gbnf = ToolCallGrammar.BuildForToolCall(Tools);

            // `|` binds the whole sequence to its left, so an ungrouped enum lets the alternatives
            // escape: `args-0 ::= ... "\"kind\":" "any" | "book"` also accepts a bare `book` as a
            // complete arguments object. The group is what keeps them attached to `kind`, so assert
            // the group opens immediately before the first value, and that the ungrouped shape --
            // the escaped key followed by a bare value -- is gone.
            gbnf.Should().Contain("(\"\\\"any\\\"");
            gbnf.Should().NotContain("\"\\\"kind\\\":\" \"any\"");
        }

        [Fact]
        public void BuildForToolCall_ReturnsNullForAnEmptyToolList()
        {
            ToolCallGrammar.BuildForToolCall(Array.Empty<LlmToolDefinition>()).Should().BeNull();
        }

        [Fact]
        public void BuildForToolSelection_EmitsOnlyTheNames()
        {
            var gbnf = ToolCallGrammar.BuildForToolSelection(Tools);

            gbnf.Should().Contain("tool-name");
            gbnf.Should().Contain("search_organizer");
            gbnf.Should().NotContain("args-0");
        }
    }

    public class ToolSchemaTests
    {
        [Fact]
        public void ParseProperties_ReadsNameTypeRequiredEnumAndDescription()
        {
            var properties = ToolSchema.ParseProperties("""
            {"type":"object","properties":{
              "kind":{"type":"string","enum":["a","b"],"description":"Which kind"},
              "page":{"type":"integer"}},
             "required":["page"]}
            """);

            properties.Should().HaveCount(2);

            var kind = properties.Single(p => p.Name == "kind");
            kind.Type.Should().Be("string");
            kind.Required.Should().BeFalse();
            kind.EnumValues.Should().Equal("a", "b");
            kind.Description.Should().Be("Which kind");

            properties.Single(p => p.Name == "page").Required.Should().BeTrue();
        }

        [Fact]
        public void ParseProperties_FallsBackToStringForUnsupportedTypes()
        {
            var properties = ToolSchema.ParseProperties(
                """{"type":"object","properties":{"nested":{"type":"object"}}}""");

            properties.Single().Type.Should().Be("string");
        }

        [Fact]
        public void ParseProperties_ReturnsEmptyForMalformedSchema()
        {
            ToolSchema.ParseProperties("{not json").Should().BeEmpty();
        }

        [Fact]
        public void FindOptionalParameters_NamesParametersTheGrammarCannotExpress()
        {
            var optional = ToolSchema.FindOptionalParameters(
                """{"type":"object","properties":{"a":{"type":"string"}},"required":[]}""");

            optional.Should().Equal("a");
        }
    }

    public class LlmToolRegistryTests
    {
        [Fact]
        public void Constructor_RejectsDuplicateToolNames()
        {
            var act = () => new LlmToolRegistry(new ILlmTool[]
            {
                new SearchOrganizerTool(new StubOrganizerStore()),
                new SearchOrganizerTool(new StubOrganizerStore())
            });

            act.Should().Throw<ArgumentException>().WithMessage("*Duplicate tool names*");
        }

        [Fact]
        public void BuildDefinitions_IsOrderedByName()
        {
            var registry = new LlmToolRegistry(new ILlmTool[]
            {
                new SetBookProgressTool(new StubOrganizerStore()),
                new SearchOrganizerTool(new StubOrganizerStore())
            });

            registry.BuildDefinitions().Select(d => d.Name)
                .Should().BeInAscendingOrder(StringComparer.Ordinal);
        }

        [Fact]
        public void Find_IsCaseInsensitive()
        {
            var registry = new LlmToolRegistry(new ILlmTool[]
            {
                new SearchOrganizerTool(new StubOrganizerStore())
            });

            registry.Find("SEARCH_ORGANIZER").Should().NotBeNull();
            registry.Find("nope").Should().BeNull();
        }

        [Fact]
        public void EstimateSchemaTokens_IsPositive()
        {
            var registry = new LlmToolRegistry(new ILlmTool[]
            {
                new SearchOrganizerTool(new StubOrganizerStore())
            });

            registry.EstimateSchemaTokens().Should().BeGreaterThan(0);
        }
    }

    public class ToolPromptBuilderTests
    {
        [Fact]
        public void BuildToolInstructions_IncludesNamesParametersAndEnumValues()
        {
            var text = ToolPromptBuilder.BuildToolInstructions(new LlmToolRegistry(new ILlmTool[]
            {
                new SearchOrganizerTool(new StubOrganizerStore())
            }).BuildDefinitions());

            text.Should().Contain("search_organizer");
            text.Should().Contain("query");
            text.Should().Contain("any|book|task");
            text.Should().Contain(ToolCallGrammar.NoToolName);
        }

        [Fact]
        public void BuildToolInstructions_ReturnsEmptyForNoTools()
        {
            ToolPromptBuilder.BuildToolInstructions(Array.Empty<LlmToolDefinition>())
                .Should().BeEmpty();
        }
    }

    public class CommandDetectorTests
    {
        [Theory]
        [InlineData("set the page of dune to 120")]
        [InlineData("what page am I on in Dune?")]
        [InlineData("show me my tasks")]
        [InlineData("update my reading progress")]
        [InlineData("поставь страницу 120 в книге Дюна")]
        [InlineData("покажи мои задачи")]
        public void LooksLikeCommand_AcceptsActionRequests(string text)
        {
            CommandDetector.LooksLikeCommand(text).Should().BeTrue();
        }

        [Theory]
        [InlineData("what is a mole?")]
        [InlineData("hello")]
        [InlineData("explain the periodic table to me in detail")]
        [InlineData("I think I might read something later, maybe")]
        public void LooksLikeCommand_RejectsOrdinaryConversation(string text)
        {
            // False positives are the expensive mistake here: they cost the user a schema prefill
            // and a grammar round trip for a question that never needed a tool.
            CommandDetector.LooksLikeCommand(text).Should().BeFalse();
        }

        /// <summary>
        /// Book-content questions, which are what <c>search_books</c> exists for.
        ///
        /// Every one of these names the book or a page, and that is not incidental — it is what
        /// carries the second signal. The gate needs an interrogative *and* a domain noun, so a
        /// question about a book's contents phrased without mentioning the book ("How is
        /// MauiNavigationService registered?") scores one and never reaches the tool. That is a
        /// deliberate trade, not an oversight: the alternative is sending a tool schema for every
        /// "how does X work" the user asks. The consequence is worth stating plainly, because it is
        /// the first thing to check when a book question comes back answered from memory.
        /// </summary>
        [Theory]
        [InlineData("What does the MAUI book say about navigation?")]
        [InlineData("find in my books where dependency injection is explained")]
        [InlineData("what does the book say on page 41")]
        [InlineData("покажи что написано в книге про навигацию")]
        public void LooksLikeCommand_AcceptsBookQuestionsThatNameTheirSource(string text)
        {
            CommandDetector.LooksLikeCommand(text).Should().BeTrue();
        }

        [Theory]
        [InlineData("How is MauiNavigationService registered?")]
        [InlineData("how does dependency injection work in maui")]
        public void LooksLikeCommand_DoesNotRouteAQuestionThatNeverNamesABook(string text)
        {
            // Pinned as a documented limitation rather than left as a trap. If the gate is ever
            // loosened, this test is where the decision has to be made explicitly.
            CommandDetector.LooksLikeCommand(text).Should().BeFalse();
        }

        [Fact]
        public void LooksLikeMutation_DetectsWriteIntent()
        {
            CommandDetector.LooksLikeMutation("set page 120 in Dune").Should().BeTrue();
            CommandDetector.LooksLikeMutation("what page am I on?").Should().BeFalse();
        }

        [Fact]
        public void Score_IsZeroForEmptyInput()
        {
            CommandDetector.Score(null).Should().Be(0);
            CommandDetector.Score("   ").Should().Be(0);
        }
    }
}
