import sys
from pathlib import Path
from xml.etree import ElementTree as ET

suites = {
    "SA.Animation.Tests": (257, "SharedRetargetTests.NonHipTranslationMatchesThePreviousSecondPassBitForBit",
                           "PlaybackTests.SyncedStepMatchesPerClipRatesForInterleavedLayersAndFadingClips",
                           "PlaybackTests.SyncedStepObservesDurationAliasedToAnEarlierPhase"),
    "SA.Balance.Arms.Tests": (7, "ArmAssistScoreTests.TheArmAssistControllerPublishesItsScorecard"),
    "SA.Balance.Evaluation.Tests": (7, "EvaluatorTests.ALimpControllerScoresZeroAndFallsEverywhere"),
    "SA.Balance.Tests": (10, "FallTests.ExtremePushesLatchFallingWithoutSteps"),
    "SA.Balance.Tuning": (5, "TunedScoreTests.TheTunedParamsPublishTheirScorecard"),
    "SA.Harness.Tests": (14, "HarnessTests.DropSettlesWithShallowPenetrationAndDecayingEnergy"),
    "SA.Humanoid.Tests": (73, "RolesTests.EveryRoleReachesThePelvisWithoutACycle"),
    "SA.Motion.Tests": (331, "InertializationTests.PublicAbiIsUnmanagedAndEngineFree"),
    "SA.PilotSweep.Tests": (6, "PilotSweep.InventoryMatchesDisk"),
    "SA.ReactionControl.Tests": (113, "ContractTests.PassiveDriveHasNoAuthorityAndAnIdentityTarget"),
    "SA.Shape.Tests": (73, "ShapeContractTests.TestsActuallyLoadTheSelectedLibraryTarget"),
    "SA.Soma.Tests": (33, "SomaBakeCliTests.InvalidFamilyJsonReportsTheMissingField"),
}
skip_allowed = {
    "SA.Soma.Tests.SomaEvalDataTests.EvalClipsRoundTripWithFeetOnTheGround",
    "SA.Soma.Tests.SomaUnretargetTests.EvalClipsRoundTripThroughSa",
}
optional = skip_allowed | {
    "SA.Animation.Tests.C08Conformance.ExtractorManifestDrivesRawReloadWhenPresent",
    *("SA.Animation.Tests.C13Contacts." + method for method in (
        "HeightRatioFromCalibrationScalesRootOnly", "KyleReverseTableRejectedForSiblingSpine",
        "TravellingRootStanceAnchorHoldsWithinBudget", "SlopeProbeHoldsAlignsAndRejectsSteep",
        "PlatformEdgeAndTeleportResetWithZeroLeakage", "TargetScalesStayUnitAndHipsOwnTranslation")),
    *("SA.Animation.Tests.C14Sweep." + method for method in (
        "RigTablesCompileWithHeightRatioFromCalibration", "StreamEveryCompatiblePairThroughBothTables", "CorpusShortfallStatedPlainly")),
    *("SA.PilotSweep.Tests.RealCorpusSweep." + method for method in (
        "RealCorpusInventory", "StreamedSweepRealCorpus", "RealCorpusShortfall")),
}


def check(project, path):
    tree = ET.parse(path)
    rows = tree.findall("./{*}Results/{*}UnitTestResult")
    identities = {(r.attrib["testId"], r.attrib["testName"]) for r in rows}
    ids = {test_id for test_id, _ in identities}
    all_names = {name for _, name in identities}
    bad = {r.attrib["testName"] for r in rows if r.get("outcome") not in {"Passed", "NotExecuted"}}
    passed = {r.attrib["testName"] for r in rows if r.get("outcome") == "Passed"}
    skipped = {r.attrib["testName"] for r in rows if r.get("outcome") == "NotExecuted"}
    floor, *required = suites[project]
    missing = {project + "." + name for name in required} - passed
    missing |= {name for name in optional if name.startswith(project + ".")} - all_names
    if tree.find("./{*}ResultSummary").attrib["outcome"] != "Completed":
        raise ValueError("test run did not complete successfully")
    if len(ids) < floor or len(rows) != len(ids) or missing or bad or skipped - skip_allowed:
        raise ValueError(f"{len(ids)} distinct / {floor} required; missing={sorted(missing)}; unexpected outcomes={sorted(bad | (skipped - skip_allowed))}")
    unresolved = all_names & optional
    unresolved.update(r.attrib["testName"] for r in rows if "awaiting extractor" in "".join(r.itertext()).lower())
    portable = sum(name not in unresolved for _, name in identities)
    print(f"{project} {path.stem}: {portable} portable passes; {len(rows) - portable} external-data cases not credited")
    for name in sorted(unresolved):
        print(f"  {name}: {'skipped' if name in skipped else 'conditional'}")
    return identities


def main():
    projects = {p.stem for p in Path("tests").glob("*/*.csproj")
                if any(n.text.strip().lower() == "true" for n in ET.parse(p).iter("IsTestProject") if n.text)}
    errors = [f"suite census mismatch: {sorted(projects ^ suites.keys())}"] if projects != suites.keys() else []
    for project in sorted(projects & suites.keys()):
        results = []
        for framework in ("net10.0", "netstandard2.1"):
            path = Path("artifacts/verify/results") / project / f"{framework}.trx"
            try:
                results.append(check(project, path))
            except (OSError, ET.ParseError, AttributeError, KeyError, ValueError) as error:
                errors.append(f"{path}: {error}")
        if len(results) == 2 and results[0] != results[1]:
            errors.append(f"{project}: framework runs discovered different test identities")
    if errors:
        sys.exit("\n".join(errors))


if __name__ == "__main__":
    main()
