using System.Text;
using System.Text.Json;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.EngineWorkspaces;
using Urbanova.Infrastructure.AiEngine;
using Urbanova.Infrastructure.Analysis;

namespace Urbanova.UnitTests.EngineWorkspace;

public sealed class EngineWorkspaceServiceTests : IDisposable
{
    private readonly WorkspaceHarness _h = new();
    private static readonly Guid P = WorkspaceHarness.ProjectId;

    public void Dispose() => _h.Dispose();

    private static AiContractErrorBody ErrorBody(string code) => new() { Error = new AiContractErrorInfo { Code = code, Message = code } };

    private async Task SeedBaselineAsync(bool alternative = false)
    {
        await _h.Service.PutDesignAsync(P, "baseline", WorkspaceHarness.Fc(2));
        if (alternative)
        {
            await _h.Service.PutDesignAsync(P, "alternative", WorkspaceHarness.Fc(3));
        }
    }

    private static List<EngineRuleInput> Rules(params (string type, object? value, string status)[] rules) =>
        rules.Select((r, i) => new EngineRuleInput
        {
            Id = "r" + (i + 1),
            RuleType = r.type,
            Value = r.value is null ? null : JsonSerializer.SerializeToElement(r.value),
            Status = r.status,
            Origin = "engine",
            Page = 1,
            ExactText = $"text {i}",
            Document = TestValues.RulesDocument,
        }).ToList();

    // ------------------------------------------------------------------ mapping of designs and rules

    [Fact]
    public async Task Analyse_maps_designs_verified_rules_unverified_count_and_compare()
    {
        await SeedBaselineAsync(alternative: true);
        await _h.Service.PutRulesAsync(P, Rules(
            ("max_height_m", TestValues.MaxHeightM, "verified"),
            ("max_floors", 4, "verified"),
            ("min_setback_m", 6.0, "candidate"),
            ("plot_area_m2", 40000, "candidate"),
            ("min_green_space_pct", 30, "rejected")));

        var state = await _h.Service.AnalyseAsync(P, null);

        var env = _h.Analyse.Requests.Should().ContainSingle().Subject;
        env.TenantId.Should().Be(TestValues.Tenant);
        env.OutputPrefix.Should().Be($"tenants/{TestValues.Tenant}/jobs/{env.JobId}");
        var json = JsonSerializer.SerializeToElement(env, AiContract2Json.WriteOptions);
        var req = json.GetProperty("request");
        req.GetProperty("objectives").EnumerateArray().Select(o => o.GetString())
            .Should().Equal("main_concerns", "surface_heat", "shade", "planning_compliance", "compare_alternatives");
        req.GetProperty("designs").EnumerateArray().Select(d => (d.GetProperty("id").GetString(), d.GetProperty("kind").GetString()))
            .Should().Equal(("baseline", "baseline"), ("alternative", "alternative"));
        req.GetProperty("compare").GetProperty("baseline_id").GetString().Should().Be("baseline");
        req.GetProperty("compare").GetProperty("alternative_ids")[0].GetString().Should().Be("alternative");
        req.GetProperty("site").GetProperty("latitude").GetDouble().Should().Be(TestValues.SiteLatitude);
        req.GetProperty("site").GetProperty("boundary").GetProperty("type").GetString().Should().Be("Polygon");

        var rules = req.GetProperty("rules");
        rules.GetProperty("unverified_count").GetInt32().Should().Be(2);
        var verified = rules.GetProperty("verified").EnumerateArray().ToList();
        verified.Select(v => v.GetProperty("rule_type").GetString()).Should().Equal("max_height_m", "max_floors");
        verified[0].GetProperty("value").GetDouble().Should().Be(TestValues.MaxHeightM);
        verified[0].GetProperty("source").GetProperty("document").GetString().Should().Be(TestValues.RulesDocument);
        verified[0].GetProperty("source").GetProperty("page").GetInt32().Should().Be(1);
        verified[0].GetProperty("source").GetProperty("text").GetString().Should().Be("text 0");

        state.LastRun.Should().NotBeNull();
        state.LastRun!.Status.Should().Be("partially_succeeded");
        state.LastRun.RequestId.Should().Be("ws-" + Guid.Parse(env.JobId).ToString("N"));
        state.LastRun.Response.GetProperty("result").TryGetProperty("comparison", out _).Should().BeTrue("the report route needs comparison, even null");
        state.LastRun.Response.GetProperty("job_id").GetString().Should().Be(env.JobId);
        state.EngineReady.Should().BeTrue();
    }

    [Fact]
    public async Task Analyse_without_alternative_has_no_compare_and_drops_the_default_compare_objective()
    {
        await SeedBaselineAsync();
        await _h.Service.AnalyseAsync(P, null);

        var req = _h.Analyse.Requests.Single().Request;
        req.Compare.Should().BeNull();
        req.Designs.Should().ContainSingle(d => d.Id == "baseline");
        req.Objectives.Should().NotContain(AiContractObjective.CompareAlternatives);
        req.Rules.Verified.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyse_uses_requested_objectives_and_rejects_unknown_ones()
    {
        await SeedBaselineAsync();
        await _h.Service.AnalyseAsync(P, ["surface_heat"]);
        _h.Analyse.Requests.Single().Request.Objectives.Should().Equal(AiContractObjective.SurfaceHeat);

        var act = () => _h.Service.AnalyseAsync(P, ["surface_heat", "weather_magic"]);
        var error = (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which;
        error.Code.Should().Be(EngineErrorCodes.EngineRejected);
        error.Status.Should().Be(422);
        error.Details.Single().Loc.Select(l => l.ToString()).Should().Equal("objectives", "1");
    }

    [Fact]
    public async Task Analyse_without_baseline_is_no_design_and_without_site_is_no_site()
    {
        var act = () => _h.Service.AnalyseAsync(P, null);
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.NoDesign);

        using var noSite = new WorkspaceHarness(withSite: false);
        var act2 = () => noSite.Service.AnalyseAsync(WorkspaceHarness.ProjectId, null);
        (await act2.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.NoSite);
        _h.Analyse.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Analyse_job_running_on_the_engine_is_409_and_not_retried()
    {
        await SeedBaselineAsync();
        _h.Analyse.Failures.Enqueue(new AiEngineAnalyseException(AiEngineAnalyseFailureKind.UpstreamError, "running", 409, ErrorBody("job_running")));

        var act = () => _h.Service.AnalyseAsync(P, null);
        var error = (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which;
        error.Code.Should().Be(EngineErrorCodes.JobRunning);
        error.Status.Should().Be(409);
        _h.Analyse.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task Analyse_retries_a_504_with_a_fresh_job_id_then_succeeds()
    {
        await SeedBaselineAsync();
        _h.Analyse.Failures.Enqueue(new AiEngineAnalyseException(AiEngineAnalyseFailureKind.DeadlineMockOnly, "deadline", 504, ErrorBody("deadline")));

        var state = await _h.Service.AnalyseAsync(P, null);

        state.LastRun.Should().NotBeNull();
        _h.Analyse.Requests.Should().HaveCount(2);
        _h.Analyse.Requests[0].JobId.Should().NotBe(_h.Analyse.Requests[1].JobId);
        _h.Delays.Should().ContainSingle();
    }

    [Fact]
    public void Run_gate_allows_one_analyse_per_project()
    {
        var gate = new EngineRunGate();
        gate.TryEnter(P).Should().BeTrue();
        gate.TryEnter(P).Should().BeFalse();
        gate.TryEnter(Guid.NewGuid()).Should().BeTrue();
        gate.Exit(P);
        gate.TryEnter(P).Should().BeTrue();
    }

    // ------------------------------------------------------------------ rules

    [Fact]
    public async Task PutRules_rejects_unknown_types_non_numbers_and_two_verified_of_one_type()
    {
        var rules = Rules(("max_height_m", 16.0, "verified"), ("not_a_rule", 1, "candidate"), ("max_floors", "four", "candidate"),
            ("max_height_m", 18.0, "verified"));

        var act = () => _h.Service.PutRulesAsync(P, rules);
        var error = (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which;
        error.Code.Should().Be(EngineErrorCodes.EngineRejected);
        error.Status.Should().Be(422);
        error.Details.Select(d => string.Join('.', d.Loc.Select(l => l.ToString())))
            .Should().BeEquivalentTo("rules.1.ruleType", "rules.2.value", "rules.3.status");
        _h.Store.Rows.Should().BeEmpty("nothing is saved when validation fails");
    }

    [Fact]
    public async Task PutRules_accepts_a_rule_type_the_engine_returned_and_a_candidate_without_value()
    {
        _h.Engine.Answers.Enqueue(() => WorkspaceHarness.Json(
            """{"pages":1,"pages_not_read":[],"warnings":[],"conflicts":[],"issues":[],"pages_read_by_ocr":[],"candidates":[{"rule_type":"max_basement_depth_m","page":1,"exact_text":"x","value":null,"confidence":"low","notes":[],"unit":"m"}]}"""));
        await _h.Service.ExtractRulesAsync(P, Upload.Of("doc.pdf"));

        var state = await _h.Service.PutRulesAsync(P, Rules(("max_basement_depth_m", null, "candidate")));
        state.Rules.Should().ContainSingle(r => r.RuleType == "max_basement_depth_m" && r.Value == null);
    }

    [Fact]
    public async Task ExtractRules_replaces_unreviewed_engine_candidates_and_keeps_verified_and_on_device_rules()
    {
        var input = Rules(("max_height_m", 16.0, "verified"), ("max_floors", 4, "candidate"), ("min_setback_m", 6.0, "candidate"));
        input[2].Origin = "on_device";
        await _h.Service.PutRulesAsync(P, input);
        _h.Engine.Answers.Enqueue(() => WorkspaceHarness.Json(
            """{"pages":2,"pages_with_text":2,"pages_read_by_ocr":[],"ocr_available":true,"conflicts":[{"rule_type":"plot_area_m2"}],"issues":[],"pages_not_read":[2],"warnings":["page 2 not read"],"candidates":[{"rule_type":"max_building_coverage_pct","page":1,"exact_text":"Building coverage shall not exceed 35%","value":35.0,"confidence":"medium","notes":[],"unit":"%"}]}"""));

        var state = await _h.Service.ExtractRulesAsync(P, Upload.Of(TestValues.RulesDocument));

        state.Rules.Select(r => (r.RuleType, r.Status, r.Origin)).Should().BeEquivalentTo(new[]
        {
            ("max_height_m", "verified", "engine"),
            ("min_setback_m", "candidate", "on_device"),
            ("max_building_coverage_pct", "candidate", "engine"),
        });
        var fresh = state.Rules.Single(r => r.RuleType == "max_building_coverage_pct");
        fresh.Value.Should().Be(TestValues.CoveragePct);
        fresh.Document.Should().Be(TestValues.RulesDocument);
        fresh.ExactText.Should().Be("Building coverage shall not exceed 35%");
        state.RulesExtraction!.Pages.Should().Be(2);
        state.RulesExtraction.Document.Should().Be(TestValues.RulesDocument);
        state.RulesExtraction.PagesNotRead!.Value.GetArrayLength().Should().Be(1);
    }

    // ------------------------------------------------------------------ plan

    [Fact]
    public async Task UploadPlan_sends_the_project_site_and_stores_the_design()
    {
        _h.Engine.Answers.Enqueue(() => WorkspaceHarness.Json(
            "{\"detected_type\":\"dxf\",\"warnings\":[],\"summary\":{\"by_type\":{\"building\":2}},\"features\":" + WorkspaceHarness.Fc(2).GetRawText() + "}"));

        var state = await _h.Service.UploadPlanAsync(P, Upload.Of("plan.dxf"), TestValues.UtmZone36N, "alternative");

        var site = JsonDocument.Parse(_h.Engine.Calls.Single().Body!).RootElement;
        site.GetProperty("latitude").GetDouble().Should().Be(TestValues.SiteLatitude);
        site.GetProperty("boundary").GetProperty("type").GetString().Should().Be("Polygon");
        var design = state.Designs.Should().ContainSingle().Subject;
        design.Id.Should().Be("alternative");
        design.Kind.Should().Be("alternative");
        design.Features.GetProperty("features").GetArrayLength().Should().Be(2);
        design.Summary!.Value.GetProperty("by_type").GetProperty("building").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task UploadPlan_maps_an_engine_415_to_engine_rejected_with_its_code()
    {
        _h.Engine.Answers.Enqueue(() => throw new EngineCallException("unsupported", 415, "unsupported_file"));
        var act = () => _h.Service.UploadPlanAsync(P, Upload.Of("plan.dwg"), null, "baseline");
        var error = (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which;
        error.Code.Should().Be(EngineErrorCodes.EngineRejected);
        error.EngineCode.Should().Be("unsupported_file");
        _h.Engine.Calls.Should().HaveCount(1);
    }

    [Fact]
    public async Task PutDesign_rejects_a_non_feature_collection_and_unknown_designs()
    {
        var act = () => _h.Service.PutDesignAsync(P, "baseline", WorkspaceHarness.Json("""{"type":"Feature"}"""));
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.EngineRejected);

        var act2 = () => _h.Service.PutDesignAsync(P, "option-3", WorkspaceHarness.Fc());
        (await act2.Should().ThrowAsync<EngineWorkspaceException>()).Which.Status.Should().Be(404);

        await SeedBaselineAsync(alternative: true);
        (await _h.Service.DeleteAlternativeAsync(P)).Designs.Select(d => d.Id).Should().Equal("baseline");
    }

    // ------------------------------------------------------------------ reports

    [Fact]
    public async Task Report_without_a_run_is_no_run()
    {
        var act = () => _h.Service.ReportAsync(P, "en");
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.NoRun);
    }

    [Fact]
    public async Task Report_sends_result_request_and_prefix_verifies_the_pdf_and_streams_it()
    {
        await SeedBaselineAsync();
        await _h.Service.AnalyseAsync(P, null);
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7 fake report");
        _h.Engine.OnReport = body => _h.WriteReport(body, pdf);

        var state = await _h.Service.ReportAsync(P, "ar");

        var sent = JsonDocument.Parse(_h.Engine.Calls.Single(c => c.Route == "report").Body!).RootElement;
        var jobId = _h.Analyse.Requests.Single().JobId;
        sent.GetProperty("output_prefix").GetString().Should().Be($"tenants/{TestValues.Tenant}/jobs/{jobId}/report");
        sent.GetProperty("tenant_id").GetString().Should().Be(TestValues.Tenant);
        sent.GetProperty("lang").GetString().Should().Be("ar");
        sent.GetProperty("design_id").GetString().Should().Be("baseline");
        sent.GetProperty("result").GetProperty("status").GetString().Should().Be("partially_succeeded");
        sent.GetProperty("request").GetProperty("contract_version").GetString().Should().Be("2.0");
        sent.GetProperty("project").GetProperty("name").GetString().Should().Be(TestValues.ProjectName);
        sent.GetProperty("project").GetProperty("location_label").GetString().Should().Be(TestValues.LocationLabel);

        state.Reports.Ar!.Bytes.Should().Be(pdf.Length);
        state.Reports.En.Should().BeNull();

        var file = await _h.Service.OpenReportAsync(P, "ar");
        using var read = new MemoryStream();
        await file.Content.CopyToAsync(read);
        read.ToArray().Should().Equal(pdf);
    }

    [Fact]
    public async Task Report_with_a_sha256_mismatch_is_report_mismatch_and_nothing_is_stored()
    {
        await SeedBaselineAsync();
        await _h.Service.AnalyseAsync(P, null);
        _h.Engine.OnReport = body => _h.WriteReport(body, Encoding.ASCII.GetBytes("%PDF tampered"), claimedSha: new string('a', 64));

        var act = () => _h.Service.ReportAsync(P, "en");
        var error = (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which;
        error.Code.Should().Be(EngineErrorCodes.ReportMismatch);
        error.Status.Should().Be(502);
        (await _h.Service.GetAsync(P)).Reports.En.Should().BeNull();
    }

    [Fact]
    public async Task Report_with_a_size_mismatch_is_report_mismatch()
    {
        await SeedBaselineAsync();
        await _h.Service.AnalyseAsync(P, null);
        _h.Engine.OnReport = body => _h.WriteReport(body, Encoding.ASCII.GetBytes("%PDF ok"), claimedBytes: 99);

        var act = () => _h.Service.ReportAsync(P, "en");
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.ReportMismatch);
    }

    [Fact]
    public async Task Stored_report_changed_on_disk_is_report_mismatch_on_download()
    {
        await SeedBaselineAsync();
        await _h.Service.AnalyseAsync(P, null);
        _h.Engine.OnReport = body => _h.WriteReport(body, Encoding.ASCII.GetBytes("%PDF original"));
        await _h.Service.ReportAsync(P, "en");

        foreach (var pdf in Directory.GetFiles(_h.FileStoreRoot, "report.pdf", SearchOption.AllDirectories))
        {
            File.WriteAllText(pdf, "%PDF replaced");
        }

        var act = () => _h.Service.OpenReportAsync(P, "en");
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.ReportMismatch);
    }

    [Fact]
    public async Task VerifyFile_refuses_a_path_outside_the_file_store()
    {
        var act = () => EngineWorkspaceService.VerifyFileAsync(_h.FileStoreRoot, "../outside.pdf", 1, new string('0', 64), CancellationToken.None);
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.ReportMismatch);
    }
    [Fact]
    public async Task Analyse_stops_after_exactly_two_retries_on_repeated_504s()
    {
        await SeedBaselineAsync();
        for (var i = 0; i < 5; i++)
        {
            _h.Analyse.Failures.Enqueue(new AiEngineAnalyseException(AiEngineAnalyseFailureKind.DeadlineMockOnly, "deadline", 504, ErrorBody("deadline")));
        }

        var act = () => _h.Service.AnalyseAsync(P, null);
        var error = (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which;
        error.Code.Should().Be(EngineErrorCodes.EngineDeadline);
        error.Status.Should().Be(504);
        _h.Analyse.Requests.Should().HaveCount(1 + EngineRetryPolicy.MaxRetries);
        _h.Delays.Should().HaveCount(EngineRetryPolicy.MaxRetries);

        // the per-project gate is released after a failure
        _h.Analyse.Failures.Clear();
        (await _h.Service.AnalyseAsync(P, null)).LastRun.Should().NotBeNull();
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(1e9)]
    public async Task PutRules_stores_any_finite_number_and_leaves_range_checks_to_the_engine(double value)
    {
        var state = await _h.Service.PutRulesAsync(P, Rules(("min_setback_m", value, "verified")));
        state.Rules.Single().Value.Should().Be(value);
    }

    [Fact]
    public async Task PutRules_verified_rule_without_value_and_page_zero_are_rejected()
    {
        var rules = Rules(("max_height_m", null, "verified"));
        rules[0].Page = 0;
        var act = () => _h.Service.PutRulesAsync(P, rules);
        var error = (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which;
        error.Details.Select(d => string.Join('.', d.Loc.Select(l => l.ToString()))).Should().BeEquivalentTo("rules.0.value", "rules.0.page");
    }

    [Fact]
    public async Task PutRules_with_an_empty_list_clears_the_rules()
    {
        await _h.Service.PutRulesAsync(P, Rules(("max_height_m", TestValues.MaxHeightM, "verified")));
        (await _h.Service.PutRulesAsync(P, [])).Rules.Should().BeEmpty();
    }

    [Fact]
    public async Task PutDesign_accepts_exactly_the_feature_limit_and_rejects_one_more()
    {
        (await _h.Service.PutDesignAsync(P, "baseline", WorkspaceHarness.Fc(AiContract2.MaxFeaturesPerDesign)))
            .Designs.Single().Features.GetProperty("features").GetArrayLength().Should().Be(AiContract2.MaxFeaturesPerDesign);

        var act = () => _h.Service.PutDesignAsync(P, "baseline", WorkspaceHarness.Fc(AiContract2.MaxFeaturesPerDesign + 1));
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.EngineRejected);
    }

    [Fact]
    public async Task Upload_of_an_empty_file_is_rejected_before_the_engine_is_called()
    {
        var act = () => _h.Service.ExtractRulesAsync(P, Upload.Of("empty.pdf", ""));
        (await act.Should().ThrowAsync<EngineWorkspaceException>()).Which.Code.Should().Be(EngineErrorCodes.EngineRejected);
        _h.Engine.Calls.Should().BeEmpty();
    }
}
