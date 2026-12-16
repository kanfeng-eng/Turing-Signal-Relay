from pathlib import Path
import hashlib
migrations = Path("server/Evaluation/Migrations")
source = migrations / "ContestDbModelSnapshot.cs"
destination = migrations / "20261215120500_PersonalMatchInbox.Designer.cs"
s = source.read_text(encoding="utf-8-sig").replace("using Microsoft.EntityFrameworkCore.Infrastructure;","using Microsoft.EntityFrameworkCore.Infrastructure;\nusing Microsoft.EntityFrameworkCore.Migrations;")
s = s.replace("    partial class ContestDbModelSnapshot : ModelSnapshot", "    [Migration(\"20261215120500_PersonalMatchInbox\")]\n    partial class PersonalMatchInbox")
s = s.replace("BuildModel(ModelBuilder modelBuilder)", "BuildTargetModel(ModelBuilder modelBuilder)")
raw = s.encode("utf-8")
expected = "54a966a50932868e4167bd84871b5b82d14f588780cd24e3b8a4d3217b7fa6b9"
assert hashlib.sha256(raw).hexdigest() == expected, "Patched snapshot is not the expected model."
if destination.exists() and destination.read_bytes() != raw:
    raise SystemExit("Generated target exists and differs; refusing to overwrite.")
destination.write_bytes(raw)
