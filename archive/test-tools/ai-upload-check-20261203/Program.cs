using TuringSignalRelay.Evaluation;
foreach (string file in args) {
 await using var input = File.OpenRead(file);
 var package = await SubmissionPackage.ReadAsync(input, CancellationToken.None);
 if (package.Manifest.Version != "1.1.0" || package.Source.Length == 0) throw new Exception("Invalid package");
 Console.WriteLine("PLATFORM_PACKAGE_PASSED " + package.Manifest.Name + " bytes=" + package.Source.Length);
}
