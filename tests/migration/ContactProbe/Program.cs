using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using System.Text.Json;

// Generate a throwaway test ring. No production key path, account, CLI secret or network is accepted.
if(args.Length!=1) throw new InvalidOperationException("synthetic root required");
var root = new DirectoryInfo(Path.GetFullPath(args[0]));
if(root.Parent?.Parent?.Name!="work" || root.Parent?.Parent?.Parent?.Name!="acceptance" ||
    !root.Parent.Name.StartsWith("negative-") || !root.Name.StartsWith("copy-") ||
    !JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName,"fixture.json"))).RootElement.GetProperty("fakeFixture").GetBoolean())
    throw new InvalidOperationException("Only generated negative test folders allowed.");
var dir=Path.Combine(root.FullName,"data","keys");
if(Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
    throw new InvalidOperationException("existing keys not allowed");
var provider=DataProtectionProvider.Create(Directory.CreateDirectory(dir),x=>x.SetApplicationName("TuringSignalRelay.Contest"));
var value=provider.CreateProtector("TSR.DossierContact.v1").Protect("test-only@example.invalid");
using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=Path.Combine(root.FullName,"data","contest.db"),
    Mode=SqliteOpenMode.ReadWrite, Pooling=false}.ToString());
db.Open();
using var cmd=db.CreateCommand();
cmd.CommandText="INSERT INTO TeamDossierContacts SELECT MIN(Id), @data, NULL,0,1,'2026-12-14 12:00:00','2027-02-15 12:00:00','TEST-ONLY' FROM Teams";
cmd.Parameters.AddWithValue("@data",value);
if(cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException();
