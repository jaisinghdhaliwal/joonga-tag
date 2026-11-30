using MetadataTransfer.Core;
using System.Text.Json;

var passed=0;
void Check(bool value,string label){if(!value)throw new Exception("FAILED: "+label);Console.WriteLine("PASS "+label);passed++;}
var root=Path.Combine(Path.GetTempPath(),"MetadataTransfer-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
    var timestamp = CaptureTimestamp.Parse("2026:07:19 23:59:40.125+02:00");
    Check(timestamp?.Shifted(30) == "2026:07:20 00:00:10.125+02:00", "shift preserves fraction and offset across midnight");
    Check(CaptureTimestamp.Instant(new Dictionary<string,string>
        { ["ExifIFD:DateTimeOriginal"]="2026:07:19 12:10:00", ["ExifIFD:OffsetTimeOriginal"]="+02:00" }, 0, -600)
        == new DateTime(2026,7,19,10,0,0), "GPX matching uses the camera offset and clock correction");
    Check(CaptureTimestamp.Instant(new Dictionary<string,string>
        { ["ExifIFD:DateTimeOriginal"]="2026:07:19 12:10:00", ["ExifIFD:SubSecTimeOriginal"]="025" }, 0, 0)
        == new DateTime(2026,7,19,12,10,0,25), "GPX matching uses EXIF subseconds with leading zeroes");
    var gpxPath = Path.Combine(root, "track.gpx");
    File.WriteAllText(gpxPath, """<gpx xmlns="http://www.topografix.com/GPX/1/1"><trk><trkseg><trkpt lat="50" lon="179"><time>2026-07-19T10:00:00Z</time></trkpt><trkpt lat="52" lon="-179"><time>2026-07-19T10:02:00Z</time></trkpt><trkpt lat="54" lon="-178"><time>2026-07-19T10:20:00Z</time></trkpt></trkseg></trk></gpx>""");
    var track = new GpxTrack(gpxPath);
    Check(track.LocationAt("test", new DateTime(2026,7,19,10,1,0)) is { Latitude:51, Longitude:-180 },
        "GPX interpolates across the antimeridian");
    Check(track.LocationAt("test", new DateTime(2026,7,19,10,8,0)) is null, "GPX leaves long gaps unmatched");
    var source=Path.Combine(root,"originals");var export=Path.Combine(root,"exports");Directory.CreateDirectory(source);Directory.CreateDirectory(export);
    var a=Path.Combine(source,"Photo.ARW");var b=Path.Combine(export,"photo-HDR.AVIF");File.WriteAllText(a,"");File.WriteAllText(b,"");
    var pairs=Matching.Compare([a],[b]);Check(pairs.Length==1&&pairs[0].Matched,"case-insensitive HDR matching across image formats");
    Check(!Matching.Compare([a],[Path.Combine(export,"Photo.mp4")])[0].Matched,"never match photo to video");
    Check(!Matching.Compare([a,a.Replace(".ARW",".DNG")],[b])[0].Matched,"ambiguous originals skipped");
    Check(!Matching.Compare([a],[a])[0].Matched,"same path copy skipped");
    var paris = Path.Combine(source, "Trip", "Paris", "Photo.ARW");
    var geneva = Path.Combine(source, "Trip", "Geneva", "Photo.NEF");
    var parisExport = Path.Combine(export, "Trip", "Paris", "PHOTO-HDR.avif");
    Check(Matching.Compare([paris, geneva], [parisExport], source, export)[0].Original == paris,
        "mirrored folder resolves duplicate HDR stems across extensions");
    Check(!Matching.Compare([paris, geneva], [parisExport])[0].Matched,
        "loose-file matches never guess folder roots");
    Check(!Matching.Compare([paris, geneva], [b], source, export)[0].Matched,
        "a flattened export remains ambiguous");
    Check(!Matching.Compare([paris, geneva, Path.ChangeExtension(paris, "dng")], [parisExport], source, export)[0].Matched,
        "duplicate originals inside a mirrored folder remain ambiguous");
    var hdr = Path.Combine(source, "Other", "Photo-HDR.dng");
    Check(Matching.Compare([paris, geneva, hdr], [parisExport], source, export)[0].Original == hdr,
        "exact HDR stem takes precedence over a mirrored suffix fallback");
    Directory.CreateDirectory(Path.Combine(source,"nested"));File.WriteAllText(Path.Combine(source,"nested","Clip.MP4"),"");
    Check(Matching.Expand([source]).Count==2,"recursive media expansion");
    Check(Matching.Expand([source,a]).Count==2,"overlapping drops deduplicated");
    var workflow=new Workflow("one","Camera","My Workflows",["-Make=Sony","-Model=ILCE-7C"]);
    var library=new WorkflowStore(Path.Combine(root,"Workflows.json"));library.Save([workflow]);Check(library.Load().Single()==workflow || library.Load().Single().Operations.SequenceEqual(workflow.Operations),"workflow disk round trip");
    var mac="""{"format":"MetadataTransferWorkflows","version":1,"presets":[{"id":"mac","name":"Mac camera","category":"My Workflows","operations":["-Make=Sony","-Model=ILCE-7C"]}]}""";
    Check(WorkflowStore.Decode(mac)[0].Operations.SequenceEqual(workflow.Operations),"Mac workflow archive compatibility");
    Check(WorkflowStore.Decode(JsonSerializer.Serialize(new[]{workflow},WorkflowStore.Json)).Length==1,"legacy workflow array import");
    Check(WorkflowStore.Merge([workflow],[workflow]).Length==1,"exact duplicate workflow skipped");
    Check(WorkflowStore.Merge([workflow],[workflow with {Operations=workflow.Operations.Reverse().ToArray()}]).Length==2,"operation order preserved on import");
    library.Save([]);Check(library.Load().Length==0,"deleted workflows remain deleted on restart");
    Check(!WorkflowRules.Valid("-execute")&&!WorkflowRules.Valid("-Artist=one\n-execute")&&WorkflowRules.Valid("-Artist=A B")&&WorkflowRules.Valid("-CreateDate<DateTimeOriginal"),"operation validation");
    var t1=new Dictionary<string,string>{{"IFD0:Make","Sony"},{"XMP-dc:Title","One"}};
    var t2=new Dictionary<string,string>{{"XMP-tiff:Make","Sony"},{"XMP-dc:Title","Two"}};
    var refs=new Dictionary<string,string>{{"ExifIFD:LensModel","Original lens"},{"Composite:Aperture","2.8"}};
    var fields=Metadata.Build([t1,t2],[refs]);
    Check(fields.Count(f=>f.Name=="Make")==1&&!fields.Single(f=>f.Name=="Make").Mixed,"camera aliases merge across selected files");
    Check(fields.Single(f=>f.Name=="Title").Mixed,"mixed values detected");
    Check(fields.Single(f=>f.Tag=="ExifIFD:LensModel").Value==""&&fields.Single(f=>f.Tag=="ExifIFD:LensModel").Writable,"reference-only missing fields remain editable without copying values");
    Check(fields.Any(f=>f.Name=="ExposureTime"&&f.Writable)&&fields.Any(f=>f.Name=="GPSLongitude"&&f.Writable),"missing common capture and location fields available");
    Check(fields.Single(f=>f.Tag=="Composite:Aperture").WriteTag=="FNumber","calculated aperture routes to stored tag");
    var missing=Metadata.Build([t1,new Dictionary<string,string>()],[]);Check(missing.Single(f=>f.Name=="Make").Mixed,"missing vs populated field is mixed");
    var executable=args.FirstOrDefault()??ExifService.Find(null);
    if(executable is not null)
    {
        var exif=new ExifService(executable);
        foreach(var extension in new[]{"jpg","mp4"})
        {
            var path=Path.Combine(root,"edit."+extension);File.Copy(Path.Combine(AppContext.BaseDirectory,"Fixtures","sample."+extension),path);
            var before=File.GetLastWriteTimeUtc(path);
            var result=await exif.WriteAsync(path,["-Make=Sony","-Model=ILCE-7C","-LensModel=Test Lens","-FNumber=2.8","-ExposureTime=1/125","-Artist=Literal $() ; text"]);
            Check(result.Success,extension+" write and camera read-back verification");
            var read=await exif.ReadAsync(path);Check(read.Any(x=>x.Key.EndsWith(":LensModel")&&x.Value=="Test Lens"),extension+" creates absent lens metadata");
            Check(read.Any(x=>x.Key.EndsWith(":Artist")&&x.Value=="Literal $() ; text"),extension+" arguments remain literal, no shell execution");
            Check(File.Exists(path+"_original"),extension+" backup retained");Check(Math.Abs((File.GetLastWriteTimeUtc(path)-before).TotalSeconds)<2,extension+" modification date preserved");
            var dest=Path.Combine(root,"copy."+extension);File.Copy(Path.Combine(AppContext.BaseDirectory,"Fixtures","sample."+extension),dest);
            var copied=await exif.CopyAsync(new(path,dest,"Matched"));Check(copied.Success,extension+" full writable metadata copy");
            Check((await exif.ReadAsync(dest)).Any(x=>x.Key.EndsWith(":Model")&&x.Value=="ILCE-7C"),extension+" copied camera model persisted");
        }
        foreach (var extension in new[] { "jpg", "mp4" })
        {
            var path = Path.Combine(root, "géotag sample." + extension);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample." + extension), path);
            const double latitude = -33.4578123, longitude = -70.6482764;
            var result = await exif.WriteLocationAsync(path, latitude, longitude, ["-Artist=Workspace draft"]);
            var point = await exif.LocationAsync(path);
            Check(result.Success && point is not null && Math.Abs(point.Latitude - latitude) < 0.000001 &&
                Math.Abs(point.Longitude - longitude) < 0.000001, extension + " saves and verifies a south/west map pin");
            var tags = await exif.ReadAsync(path);
            Check(tags.Any(tag=>tag.Key.EndsWith(":Artist")&&tag.Value=="Workspace draft"),extension+" saves GPS and a metadata edit together");
            Check(extension == "jpg" ? tags.ContainsKey("GPS:GPSLatitudeRef") && tags.ContainsKey("GPS:GPSLongitudeRef")
                : tags.ContainsKey("Keys:GPSCoordinates"), extension + " writes native location tags");
            result = await exif.WriteLocationAsync(path, 0, 0);
            point = await exif.LocationAsync(path);
            Check(result.Success && point is { Latitude: 0, Longitude: 0 } && File.Exists(path + "_original"),
                extension + " replaces the pin with zero coordinates and keeps the backup");
        }
        var jpeg = Path.Combine(root,"géotag sample.jpg");
        var video = Path.Combine(root,"géotag sample.mp4");
        var noGps = Path.Combine(root,"edit.jpg");
        var sidecar = Path.Combine(root, "photo.jpg.xmp");
        var title = "Proof, with \"quotes\"";
        Check((await exif.WriteAsync(noGps, [$"-XMP-dc:Title={title}"])).Success, "source photo gets an XMP title");
        var photoBytes = File.ReadAllBytes(noGps);
        Check((await exif.ExportXmpAsync(noGps, sidecar, CancellationToken.None)).Success, "export photo metadata to XMP");
        var xmp = await exif.ReadScalarXmpAsync(sidecar, CancellationToken.None);
        Check(xmp.GetValueOrDefault("XMP-dc:Title") == title &&
            xmp.GetValueOrDefault("XMP-exifEX:LensModel") == "Test Lens", "read XMP title and mapped EXIF lens");
        Check(photoBytes.SequenceEqual(File.ReadAllBytes(noGps)), "sidecar export does not modify source media");
        var sidecarBytes = File.ReadAllBytes(sidecar);
        Check(!(await exif.ExportXmpAsync(video, sidecar, CancellationToken.None)).Success &&
            sidecarBytes.SequenceEqual(File.ReadAllBytes(sidecar)), "sidecar export preserves existing files");
        Check((await exif.WriteAsync(video, [$"-XMP-dc:Title={xmp["XMP-dc:Title"]}"])).Success &&
            (await exif.ReadScalarXmpAsync(video, CancellationToken.None)).GetValueOrDefault("XMP-dc:Title") == title,
            "sidecar scalar metadata writes to MP4 and reads back");
        var richTags = new[] { "-XMP-dc:Subject=first, item", "-XMP-dc:Subject=[second]",
            "-XMP-dc:Title=Title", "-XMP-dc:Title-fr=Titre", "-XMP-iptcExt:LocationShown={City=Paris|, France}" };
        Check((await exif.WriteAsync(noGps, richTags)).Success, "write list, translated and structured XMP fixture");
        var richOperations = await exif.ReadXmpOperationsAsync(noGps, CancellationToken.None);
        Check(richTags.All(richOperations.Contains) && (await exif.WriteAsync(jpeg, richOperations)).Success &&
            richTags.All((await exif.ReadXmpOperationsAsync(jpeg, CancellationToken.None)).Contains),
            "read, stage and write list, translated and structured XMP without flattening");
        Check(InterchangeFormats.UnprotectCsv(InterchangeFormats.ProtectCsv("-1")) == "-1" &&
            InterchangeFormats.UnprotectCsv(InterchangeFormats.ProtectCsv("'=literal")) == "'=literal" &&
            !InterchangeFormats.ValidCsvField("File:FileName") && InterchangeFormats.ValidCsvField("ExifIFD:LensModel"),
            "CSV export protection reverses and imports only metadata columns");
        Check((await exif.WriteAsync(video, [$"-ItemList:CoverArt<={jpeg}"])).Success &&
            (await exif.ReadAsync(video)).ContainsKey("ItemList:CoverArt"),
            "attach JPEG cover artwork to an MP4 through the metadata writer");
        Check((await exif.WriteAsync(video, ["-ItemList:CoverArt="])).Success &&
            !(await exif.ReadAsync(video)).ContainsKey("ItemList:CoverArt"),
            "remove embedded cover artwork through the metadata writer");
        var batch = await exif.ReadWorkspaceBatchAsync([jpeg,video,noGps,Path.Combine(root,"missing.jpg")],CancellationToken.None);
        Check(batch.Count==3&&batch[jpeg].Location is {Latitude:0,Longitude:0}&&
            batch[video].Location is {Latitude:0,Longitude:0}&&batch[noGps].Location is null&&
            batch[jpeg].Tags.Values.Contains("Workspace draft"),"batch returns usable JPEG, MP4 and untagged rows despite a missing file");
        var requests = Enumerable.Range(0, 60).Select(i => Path.Combine(root, $"missing-{i}.jpg")).Append(jpeg).Append(video);
        var review = await exif.ReadMetadataBatchAsync(requests, CancellationToken.None, ["XMP-dc:Title"]);
        Check(review.Count == 2 && review[jpeg].GetValueOrDefault("XMP-dc:Title") == "Title" &&
            review[video].GetValueOrDefault("XMP-dc:Title") == title &&
            review.Values.All(tags => !tags.ContainsKey("File:FileSize")),
            "selective review reads continue after an entirely missing chunk");
    }
    else Console.WriteLine("SKIP ExifTool integration: pass the executable path to enable it.");
    Console.WriteLine($"{passed} checks passed.");
}
finally{Directory.Delete(root,true);}
