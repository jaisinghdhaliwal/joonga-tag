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
    Check(Metadata.Category("QuickTime:CurrentTime") == "Video" &&
        Metadata.Category("QuickTime:PosterTime") == "Video" &&
        Metadata.Category("Canon:DaylightSavings") == "Dates & Times" &&
        UnifiedDateSupport.ReadableGroup("Track2") == "Track 2",
        "playback-head times move to Video, DST tags to Dates & Times, and track groups format cleanly");
    Check(UnifiedDateSupport.NormalizeClock("2024-10-03T02:21:40") == "2024:10:03 02:21:40" &&
        UnifiedDateSupport.EffectiveOffset("+00:00", true) == "+01:00" &&
        UnifiedDateSupport.EffectiveOffset("", true) == "+01:00" &&
        UnifiedDateSupport.EffectiveOffset("+14:00", true) == "+14:00" &&
        !UnifiedDateSupport.CanEnableDst("+14:00"),
        "unified date normalization and DST offset math respect bounds");
    var canonStored = new Dictionary<string, string>
    {
        ["ExifIFD:DateTimeOriginal"] = "2024:10:03 02:21:40",
        ["ExifIFD:OffsetTimeOriginal"] = "+01:00",
        ["Canon:DaylightSavings"] = "On"
    };
    var canonState = UnifiedDateSupport.ReadFileState("photo.jpg", canonStored, null, null, null);
    Check(canonState.Clock == "2024:10:03 02:21:40" && canonState.BaseOffset == "+00:00" &&
        canonState.EffectiveOffset == "+01:00" && canonState.Dst && canonState.HasMakerNoteDst,
        "MakerNote DST splits effective offset into base zone plus +1h");
    var canonOff = UnifiedDateSupport.StageUnifiedTimeZone("+00:00", false, "photo.jpg", canonStored, null, canonState.Dst, null);
    Check(canonOff.Edits["Canon:DaylightSavings"] == "Off" &&
        canonOff.Edits["ExifIFD:OffsetTimeOriginal"] == "+00:00",
        "toggling DST off updates existing MakerNote DST and EXIF offsets");

    Check(FilenameDateParser.Parse("IMG_20250412_143022.jpg") == "2025:04:12 14:30:22" &&
        FilenameDateParser.Parse("PXL_20250412_143022123.jpg") == "2025:04:12 14:30:22" &&
        FilenameDateParser.Parse("Screenshot 2025-04-12 at 09.05.01.png") == "2025:04:12 09:05:01" &&
        FilenameDateParser.Parse("IMG-20250412-WA0001.jpg", "18:30:00") == "2025:04:12 18:30:00" &&
        FilenameDateParser.Parse("bad-2025-02-30.jpg") is null &&
        FilenameDateParser.Parse("trip_12-04-2025_0815.jpg", "12:00:00", "dd-MM-yyyy_HHmm") == "2025:04:12 08:15:00",
        "filename date parser handles standard, date-only, invalid calendar dates, and custom formats");

    var mergedKeywords = TagValueSupport.MergeKeywordDelta(["London", "Night"], ["Street", "london"], ["Night"]);
    Check(TagValueSupport.JoinKeywords(mergedKeywords) == "London, Street" &&
        TagValueSupport.IsKeywordTag("XMP-dc:Subject") &&
        TagValueSupport.IsMultilineTag("XMP-dc:Description") &&
        TagValueSupport.IsRatingTag("XMP-xmp:Rating") &&
        TagValueSupport.IsLabelTag("XMP-xmp:Label") &&
        TagValueSupport.EnumOptions("EXIF:Orientation")?.Length == 8,
        "tag value helpers merge keyword deltas and classify tag types");

    using (var jsonArr = JsonDocument.Parse("[\"one\", \"two\"]"))
        Check(TagValueSupport.FormatExifValue(jsonArr.RootElement) == "one, two", "JSON arrays format as comma-separated strings");

    var stripOpts = new MetadataStripOptions(GpsAndLocation: true, IccProfile: true);
    Check(stripOpts.Operations().All(WorkflowRules.Valid) &&
        stripOpts.Operations().Contains("-gps:all=") &&
        stripOpts.Operations().Contains("-ICC_Profile=") &&
        new MetadataStripOptions(StripAll: true).Operations().SequenceEqual(["-all="]),
        "strip metadata presets generate valid ExifTool operations");

    Check(BatchTextTransform.Apply("Summer Trip 2024", BatchTextTransformMode.Replace, "trip", "Holiday", false, false) == "Summer Holiday 2024" &&
        BatchTextTransform.Apply("IMG_001", BatchTextTransformMode.Replace, @"_\d+$", "_edit", true, true) == "IMG_edit" &&
        BatchTextTransform.Apply("Caption", BatchTextTransformMode.Append, "", " (RAW)", false, false) == "Caption (RAW)" &&
        BatchTextTransform.Apply("Caption", BatchTextTransformMode.Prepend, "", "[OK] ", false, false) == "[OK] Caption" &&
        BatchTextTransform.Apply("Same", BatchTextTransformMode.Replace, "Missing", "X", false, false) is null,
        "batch text transform supports replace, regex, append, and prepend");

    var minimalProfile = TagProfile.BuiltIn.Single(p => p.Id == TagProfile.MinimalId);
    Check(TagCatalog.Search("rating").Any(t => t.Tag == "XMP-xmp:Rating") &&
        minimalProfile.Allows("XMP-xmp:Rating", "Rating", "Descriptive", new HashSet<string>()) &&
        !minimalProfile.Allows("ExifIFD:ISO", "ISO", "Capture Settings", new HashSet<string>()) &&
        minimalProfile.Allows("ExifIFD:ISO", "ISO", "Capture Settings", new HashSet<string> { "ExifIFD:ISO" }),
        "tag catalog search and tag visibility profiles filter tags while respecting pinned tags");

    var backupTarget = Path.Combine(root, "backup_test.jpg");
    File.WriteAllText(backupTarget, "a");
    File.WriteAllText(backupTarget + "_original", "b");
    File.WriteAllText(Path.Combine(root, "orphan_original"), "c");
    var foundBackups = OriginalBackupSupport.FindBackups([backupTarget]);
    Check(foundBackups.Length == 1 && foundBackups[0].EndsWith("backup_test.jpg_original", StringComparison.Ordinal),
        "backup discovery finds _original files only with existing companions");

    var kmlPath = Path.Combine(root, "track.kml");
    File.WriteAllText(kmlPath, """
        <kml xmlns="http://www.opengis.net/kml/2.2" xmlns:gx="http://www.google.com/kml/ext/2.2">
          <Document><Placemark><gx:Track>
            <when>2026-07-19T10:00:00Z</when>
            <when>2026-07-19T10:02:00Z</when>
            <gx:coord>179.0 50.0 100</gx:coord>
            <gx:coord>-179.0 52.0 200</gx:coord>
          </gx:Track></Placemark></Document>
        </kml>
        """);
    var kmlTrack = GeoTrack.Load(kmlPath);
    var kmlMatch = kmlTrack.LocationAt(new DateTime(2026, 7, 19, 10, 1, 0, DateTimeKind.Utc));
    Check(kmlMatch is not null && Math.Abs(kmlMatch.Latitude - 51.0) < 0.0001 &&
        Math.Abs(Math.Abs(kmlMatch.Longitude) - 180.0) < 0.0001 &&
        kmlMatch.Altitude is { } kmlAlt && Math.Abs(kmlAlt - 150.0) < 0.1,
        "KML gx:Track parses lon/lat/alt and interpolates across the antimeridian");

    var nmeaPath = Path.Combine(root, "track.nmea");
    File.WriteAllText(nmeaPath, """
        $GPGGA,100000.00,5130.0000,N,00006.0000,W,1,08,0.9,45.5,M,47.0,M,,*00
        $GPRMC,100000.00,A,5130.0000,N,00006.0000,W,0.0,0.0,190726,,,A*00
        $GPRMC,100100.00,V,0000.0000,N,00000.0000,E,0.0,0.0,190726,,,N*00
        """);
    var nmeaTrack = GeoTrack.Load(nmeaPath);
    var nmeaMatch = nmeaTrack.LocationAt(new DateTime(2026, 7, 19, 10, 0, 0, DateTimeKind.Utc));
    Check(nmeaMatch is not null && Math.Abs(nmeaMatch.Latitude - 51.5) < 0.0001 &&
        Math.Abs(nmeaMatch.Longitude + 0.1) < 0.0001 && nmeaMatch.Altitude is { } nmeaAlt && Math.Abs(nmeaAlt - 45.5) < 0.1 &&
        nmeaTrack.LocationAt(new DateTime(2026, 7, 19, 10, 1, 0, DateTimeKind.Utc)) is null,
        "NMEA parses valid RMC+GGA coordinates/altitude and ignores invalid fixes");

    var anchors = new[]
    {
        new GeoAnchor("a.jpg", "a.jpg", new DateTime(2026, 7, 19, 10, 0, 0, DateTimeKind.Utc), 50.0, 10.0, 100.0),
        new GeoAnchor("b.jpg", "b.jpg", new DateTime(2026, 7, 19, 10, 10, 0, DateTimeKind.Utc), 52.0, 12.0, 200.0)
    };
    var resolvedMissing = MissingLocationResolver.Resolve(
        [("mid.jpg", new DateTime(2026, 7, 19, 10, 5, 0, DateTimeKind.Utc)),
         ("far.jpg", new DateTime(2026, 7, 19, 12, 0, 0, DateTimeKind.Utc))],
        anchors, maxGapSeconds: 900, interpolate: true);
    Check(resolvedMissing.ContainsKey("mid.jpg") && Math.Abs(resolvedMissing["mid.jpg"].Latitude - 51.0) < 0.0001 &&
        !resolvedMissing.ContainsKey("far.jpg"),
        "missing GPS resolver interpolates within gap and skips out-of-range files");

    var addr = new ResolvedAddress("Soho", "London", "England", "United Kingdom", "GB");
    var imgAddr = addr.StagedEdits(false, new Dictionary<string, string> { ["IPTC:City"] = "Existing" }, overwriteExisting: false);
    var vidAddr = addr.StagedEdits(true, new Dictionary<string, string>(), overwriteExisting: true);
    Check(imgAddr["XMP-photoshop:City"] == "London" && !imgAddr.ContainsKey("IPTC:City") &&
        vidAddr["XMP-photoshop:Country"] == "United Kingdom" && !vidAddr.ContainsKey("IPTC:Country-PrimaryLocationName"),
        "reverse-geocoded address mapping respects video XMP-only and overwriteExisting");

    Check(GeoLocationTools.ParseAltitude(new Dictionary<string, string> { ["EXIF:GPSAltitude"] = "12.5 m", ["EXIF:GPSAltitudeRef"] = "Below Sea Level" }) == -12.5 &&
        GeoLocationTools.ParseHeading(new Dictionary<string, string> { ["EXIF:GPSImgDirection"] = "365.5" }) == 5.5 &&
        GeoLocationTools.RemoveLocationOperations.All(WorkflowRules.Valid),
        "altitude below sea level, heading normalization, and GPS removal operations validate");

    Check(Matching.Kind("track.mp3") == "audio" &&
        Matching.Kind("track.flac") == "audio" &&
        Matching.Kind("track.m4a") == "audio" &&
        Matching.Kind("track.wav") == "audio" &&
        MediaSupport.IsReadOnlyAudioExtension(".mp3") &&
        MediaSupport.IsReadOnlyAudioExtension("flac") &&
        !MediaSupport.IsReadOnlyAudioExtension(".m4a") &&
        MediaSupport.IsArtworkWritableExtension(".m4a") &&
        MediaSupport.IsArtworkWritableExtension(".mp4") &&
        MediaSupport.IsRawExtension(".arw") &&
        !MediaSupport.IsRawExtension(".jpg"),
        "MediaSupport classifies audio, artwork-writable, and RAW extensions");

    Check(MediaSupport.DetectImageFormat([0xFF, 0xD8, 0xFF, 0xE0]) == "jpg" &&
        MediaSupport.DetectImageFormat([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) == "png" &&
        MediaSupport.DetectImageFormat([0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50]) == "webp" &&
        MediaSupport.DetectImageFormat([0x49, 0x49, 0x2A, 0x00]) == "tif" &&
        MediaSupport.DetectImageFormat([0x00, 0x01, 0x02, 0x03]) == null,
        "MediaSupport detects JPEG, PNG, WebP, and TIFF magic bytes");

    var filterAll = new MediaFilter("Sony", MediaKindFilter.Photos, MediaGpsFilter.Geotagged, true);
    Check(filterAll.IsActive &&
        filterAll.Matches("DSC001.ARW", "/photos", "image", true, true, ["Sony", "ILCE-7C"]) &&
        !filterAll.Matches("DSC001.ARW", "/photos", "video", true, true, ["Sony"]) &&
        !filterAll.Matches("DSC001.ARW", "/photos", "image", false, true, ["Sony"]) &&
        !filterAll.Matches("DSC001.ARW", "/photos", "image", true, false, ["Sony"]) &&
        !filterAll.Matches("DSC001.ARW", "/photos", "image", true, true, ["Canon"]),
        "MediaFilter matches text, kind, GPS state, and pending flags");

    var leftCmp = new Dictionary<string, string>
    {
        ["EXIF:Make"] = "Sony",
        ["XMP-dc:Title"] = "Left Title",
        ["System:FileSize"] = "100 kB",
        ["Composite:Aperture"] = "2.8"
    };
    var rightCmp = new Dictionary<string, string>
    {
        ["IFD0:Make"] = "Sony",
        ["XMP-dc:Title"] = "Right Title",
        ["System:FileSize"] = "200 kB",
        ["Composite:Aperture"] = "4.0"
    };
    var cmpRows = MetadataComparison.Compare(leftCmp, rightCmp,
        new Dictionary<string, string> { ["XMP-dc:Title"] = "Matched Draft" },
        new Dictionary<string, string> { ["XMP-dc:Title"] = "Matched Draft" });
    var makeRow = cmpRows.First(r => r.Tag == "Make");
    var titleRow = cmpRows.First(r => r.Tag == "XMP-dc:Title");
    var sizeRow = cmpRows.First(r => r.Tag == "System:FileSize");
    var apertureRow = cmpRows.First(r => r.Tag == "Composite:Aperture");
    Check(!makeRow.IsDifferent &&
        !titleRow.IsDifferent && titleRow.LeftValue == "Matched Draft" &&
        sizeRow.IsDifferent && sizeRow.WriteTag is null &&
        apertureRow.IsDifferent && apertureRow.WriteTag == "FNumber" &&
        MetadataComparison.Filter(cmpRows, true, "size").Length == 1,
        "MetadataComparison consolidates aliases, overlays drafts, distinguishes read-only vs writable, and filters differences");

    Check(new Settings().AutoReverseGeocode, "Settings.AutoReverseGeocode defaults to true");
    var legacyFav = System.Text.Json.JsonSerializer.Deserialize<FavouriteLocation>("""{"name":"Legacy","latitude":51.5,"longitude":-0.1}""", WorkflowStore.Json)!;
    Check(legacyFav.Name == "Legacy" && legacyFav.ToResolvedAddress() is null,
        "legacy FavouriteLocation JSON deserializes cleanly with null address");
    var customFav = new FavouriteLocation("Studio", 51.5237, -0.1585, "221B Baker Street", "London", "Greater London", "United Kingdom", "gb");
    var favAddr = customFav.ToResolvedAddress();
    var favEdits = favAddr!.StagedEdits(isVideo: false, new Dictionary<string, string> { ["IPTC:Sub-location"] = "219 Baker Street" }, overwriteExisting: true);
    Check(favEdits.GetValueOrDefault("XMP-iptcCore:Location") == "221B Baker Street" &&
        favEdits.GetValueOrDefault("IPTC:Sub-location") == "221B Baker Street" &&
        favEdits.GetValueOrDefault("XMP-iptcCore:CountryCode") == "GB",
        "FavouriteLocation address override applies edited door number and uppercase country code");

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

        var unifiedJpg = Path.Combine(root, "unified.jpg");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.jpg"), unifiedJpg);
        var jpgDateEdits = UnifiedDateSupport.StageUnifiedDate("2024:10:03 02:21:40", unifiedJpg, new Dictionary<string, string>(), null, null, null)!;
        var jpgZoneEdits = UnifiedDateSupport.StageUnifiedTimeZone("+00:00", true, unifiedJpg, new Dictionary<string, string>(), jpgDateEdits, null, null).Edits;
        foreach (var (k, v) in jpgZoneEdits) jpgDateEdits[k] = v;
        Check((await exif.WriteAsync(unifiedJpg, jpgDateEdits.OrderBy(kv => kv.Key).Select(kv => $"-{kv.Key}={kv.Value}"))).Success,
            "write unified date and DST offset to JPEG");
        var readUnifiedJpg = await exif.ReadAsync(unifiedJpg);
        Check(readUnifiedJpg.GetValueOrDefault("ExifIFD:DateTimeOriginal") == "2024:10:03 02:21:40" &&
            readUnifiedJpg.GetValueOrDefault("ExifIFD:CreateDate") == "2024:10:03 02:21:40" &&
            readUnifiedJpg.GetValueOrDefault("IFD0:ModifyDate") == "2024:10:03 02:21:40" &&
            readUnifiedJpg.GetValueOrDefault("ExifIFD:OffsetTimeOriginal") == "+01:00" &&
            readUnifiedJpg.GetValueOrDefault("ExifIFD:OffsetTimeDigitized") == "+01:00" &&
            readUnifiedJpg.GetValueOrDefault("ExifIFD:OffsetTime") == "+01:00",
            "JPEG unified date/time, time zone, and DST round-trip");
        var clearJpgZone = UnifiedDateSupport.StageUnifiedTimeZone("", false, unifiedJpg, readUnifiedJpg, null, true, null).Edits;
        Check((await exif.WriteAsync(unifiedJpg, clearJpgZone.OrderBy(kv => kv.Key).Select(kv => $"-{kv.Key}={kv.Value}"))).Success &&
            !(await exif.ReadAsync(unifiedJpg)).ContainsKey("ExifIFD:OffsetTimeOriginal"),
            "clearing JPEG time zone removes OffsetTime tags");

        var unifiedMp4 = Path.Combine(root, "unified.mp4");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.mp4"), unifiedMp4);
        var mp4Stored = await exif.ReadAsync(unifiedMp4);
        var mp4ZonePending = UnifiedDateSupport.StageUnifiedTimeZone("+00:00", true, unifiedMp4, mp4Stored, null, null, null);
        Check(mp4ZonePending.Edits.Count == 0 && mp4ZonePending.ZoneOverride == "+01:00",
            "undated video defers zone override until Date & Time is provided");
        var mp4Edits = UnifiedDateSupport.StageUnifiedDate("2024:10:03 02:21:40", unifiedMp4, mp4Stored, null, true, mp4ZonePending.ZoneOverride)!;
        Check((await exif.WriteAsync(unifiedMp4, mp4Edits.OrderBy(kv => kv.Key).Select(kv => $"-{kv.Key}={kv.Value}"))).Success,
            "write unified date and UTC-adjusted QuickTime/Track tags to MP4");
        var readUnifiedMp4 = await exif.ReadAsync(unifiedMp4);
        Check(readUnifiedMp4.GetValueOrDefault("Keys:CreationDate") == "2024:10:03 02:21:40+01:00" &&
            readUnifiedMp4.GetValueOrDefault("QuickTime:CreateDate") == "2024:10:03 01:21:40" &&
            readUnifiedMp4.GetValueOrDefault("QuickTime:ModifyDate") == "2024:10:03 01:21:40" &&
            readUnifiedMp4.GetValueOrDefault("Track1:TrackCreateDate") == "2024:10:03 01:21:40" &&
            readUnifiedMp4.GetValueOrDefault("Track1:MediaCreateDate") == "2024:10:03 01:21:40",
            "MP4 keeps clock time in Keys:CreationDate and converts QuickTime/Track tags to UTC");
        var mp4ShiftZone = UnifiedDateSupport.StageUnifiedTimeZone("+05:30", false, unifiedMp4, readUnifiedMp4, null, true, null).Edits;
        Check((await exif.WriteAsync(unifiedMp4, mp4ShiftZone.OrderBy(kv => kv.Key).Select(kv => $"-{kv.Key}={kv.Value}"))).Success,
            "update MP4 time zone while keeping displayed clock time");
        var readShiftedMp4 = await exif.ReadAsync(unifiedMp4);
        Check(readShiftedMp4.GetValueOrDefault("Keys:CreationDate") == "2024:10:03 02:21:40+05:30" &&
            readShiftedMp4.GetValueOrDefault("QuickTime:CreateDate") == "2024:10:02 20:51:40",
            "MP4 time zone change updates UTC QuickTime date across midnight while preserving clock time");

        var phase1Jpg = Path.Combine(root, "phase1.jpg");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.jpg"), phase1Jpg);
        Check((await exif.WriteAsync(phase1Jpg, TagValueSupport.ExpandWriteOperations([
            "-XMP-dc:Subject=travel, street, travel",
            "-XMP-dc:Description=Line one\nLine two",
            "-XMP-xmp:Rating=5",
            "-XMP-xmp:Label=Green",
            "-XMP-dc:Title=Keep Title",
            "-EXIF:GPSLatitude#=51.5000000",
            "-EXIF:GPSLatitudeRef=N",
            "-EXIF:GPSLongitude#=0.1000000",
            "-EXIF:GPSLongitudeRef=W"
        ]), preserveFileModifyDate: true, keepOriginalBackups: false)).Success, "write keywords, multiline description, rating, label, and GPS without backup");
        Check(!File.Exists(phase1Jpg + "_original"), "keepOriginalBackups=false omits _original backup");
        var readPhase1 = await exif.ReadAsync(phase1Jpg);
        Check(readPhase1.GetValueOrDefault("XMP-dc:Subject") == "travel, street" &&
            readPhase1.GetValueOrDefault("XMP-dc:Description") == "Line one\nLine two" &&
            readPhase1.GetValueOrDefault("XMP-xmp:Rating") == "5" &&
            readPhase1.GetValueOrDefault("XMP-xmp:Label") == "Green",
            "keywords, multiline text, rating, and label round-trip cleanly");
        var stripGps = new MetadataStripOptions(GpsAndLocation: true).Operations();
        Check((await exif.WriteAsync(phase1Jpg, stripGps, preserveFileModifyDate: true, keepOriginalBackups: false)).Success,
            "strip GPS-only metadata");
        var afterStrip = await exif.ReadAsync(phase1Jpg);
        Check(!afterStrip.ContainsKey("GPS:GPSLatitude") && afterStrip.GetValueOrDefault("XMP-dc:Title") == "Keep Title",
            "GPS strip removes location while preserving descriptive tags");

        var altHeadingOps = GeoLocationTools.AltitudeAndHeadingEdits(-12.5, false, 245.5, false, false, (51.5, -0.1))
            .Select(kv => $"-{kv.Key}={kv.Value}")
            .Concat(["-EXIF:GPSLatitude#=51.5000000", "-EXIF:GPSLatitudeRef=N", "-EXIF:GPSLongitude#=0.1000000", "-EXIF:GPSLongitudeRef=W"]);
        Check((await exif.WriteAsync(phase1Jpg, altHeadingOps, preserveFileModifyDate: true, keepOriginalBackups: false)).Success,
            "write altitude below sea level and heading to JPEG");
        var readAltHeading = await exif.ReadAsync(phase1Jpg);
        Check(Math.Abs((GeoLocationTools.ParseAltitude(readAltHeading) ?? 0) + 12.5) < 0.05 &&
            Math.Abs((GeoLocationTools.ParseHeading(readAltHeading) ?? 0) - 245.5) < 0.05,
            "altitude and heading round-trip cleanly on JPEG");
        Check((await exif.WriteAsync(phase1Jpg, GeoLocationTools.RemoveLocationOperations, preserveFileModifyDate: true, keepOriginalBackups: false)).Success,
            "remove GPS location tags");
        var afterRemoveLoc = await exif.ReadAsync(phase1Jpg);
        Check(!afterRemoveLoc.ContainsKey("GPS:GPSLatitude") && !afterRemoveLoc.ContainsKey("GPS:GPSImgDirection") &&
            afterRemoveLoc.GetValueOrDefault("XMP-dc:Title") == "Keep Title",
            "remove location clears GPS/altitude/heading while keeping Title");

        var geoMp4 = Path.Combine(root, "geo.mp4");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.mp4"), geoMp4);
        var mp4AltHeading = GeoLocationTools.AltitudeAndHeadingEdits(120.0, false, 90.0, false, true, (51.5, -0.1))
            .Select(kv => $"-{kv.Key}={kv.Value}");
        Check((await exif.WriteAsync(geoMp4, mp4AltHeading, preserveFileModifyDate: true, keepOriginalBackups: false)).Success,
            "write 3D GPSCoordinates and heading to MP4");
        var readGeoMp4 = await exif.ReadAsync(geoMp4);
        Check(readGeoMp4.ContainsKey("Keys:GPSCoordinates") &&
            Math.Abs((GeoLocationTools.ParseAltitude(readGeoMp4) ?? 0) - 120.0) < 0.05 &&
            Math.Abs((GeoLocationTools.ParseHeading(readGeoMp4) ?? 0) - 90.0) < 0.05,
            "MP4 3D GPSCoordinates, altitude, and heading round-trip cleanly");

        var audioM4a = Path.Combine(root, "track.m4a");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.mp4"), audioM4a);
        var artJpg = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample.jpg");
        Check((await exif.WriteAsync(audioM4a, [
            "-ItemList:Title=Field Recording",
            "-ItemList:Artist=Joonga",
            "-ItemList:Album=Phase Three",
            "-ItemList:CoverArt<=" + artJpg
        ], preserveFileModifyDate: true, keepOriginalBackups: false)).Success,
            "write audio tags and cover artwork to M4A");
        var readM4a = await exif.ReadAsync(audioM4a);
        Check(Matching.Kind(audioM4a) == "audio" &&
            readM4a.GetValueOrDefault("ItemList:Title") == "Field Recording" &&
            readM4a.GetValueOrDefault("ItemList:Artist") == "Joonga" &&
            readM4a.GetValueOrDefault("ItemList:Album") == "Phase Three" &&
            MediaSupport.HasEmbeddedArtworkTag(readM4a),
            "M4A audio metadata and CoverArt tag readback succeed");
        var extractedArt = await exif.ExtractEmbeddedPreviewAsync(audioM4a, MediaSupport.ArtworkTags("m4a"));
        Check(extractedArt is { Format: "jpg" } && extractedArt.Value.Data.Length > 100,
            "extract embedded JPEG cover artwork bytes via ExifService");
        Check((await exif.WriteAsync(audioM4a, ["-ItemList:CoverArt="], preserveFileModifyDate: true, keepOriginalBackups: false)).Success,
            "remove M4A cover artwork");
        var afterRemoveArt = await exif.ReadAsync(audioM4a);
        Check(!MediaSupport.HasEmbeddedArtworkTag(afterRemoveArt) &&
            afterRemoveArt.GetValueOrDefault("ItemList:Title") == "Field Recording",
            "removing M4A cover artwork clears CoverArt while keeping Title");
    }
    else Console.WriteLine("SKIP ExifTool integration: pass the executable path to enable it.");
    Console.WriteLine($"{passed} checks passed.");
}
finally{Directory.Delete(root,true);}
