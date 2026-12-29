using System.Reflection;
using System.Text.Json;
using TsToMp4Gui;

internal static class TaskbarTests
{
    internal static void Run()
    {
        using var form = new MainForm();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        void Set(string name, object value) => typeof(MainForm).GetField(name, flags)!.SetValue(form, value);
        void Event(string json) { using var doc = JsonDocument.Parse(json); form.HandleEvent(doc.RootElement); }
        void Expect(double percent) {
            if (Math.Abs(form.TaskbarPercent - percent) > .001) throw new Exception($"Expected {percent}, actual {form.TaskbarPercent}");
        }
        Expect(0);
        Set("_plannedCount", 3); Set("_done", 1);
        Event("""{"type":"file","path":"test.ts"}""");
        Event("""{"type":"duration","seconds":100}""");
        Event("""{"type":"progress","seconds":60,"speed":"1x"}""");
        Expect(100 * 1.6 / 3);
        Set("_activeHasCm", true);
        Set("_currentWorkProgress", 0d);
        Event("""{"type":"progress","seconds":60,"speed":"1x"}""");
        Expect(100 * 1.3 / 3);
        Event("""{"type":"cm_progress","percent":80,"message":"CM"}""");
        Expect(100 * 1.9 / 3);
        Event("""{"type":"cm_progress","percent":10,"message":"export"}""");
        Expect(100 * 1.9 / 3);
        Event("""{"type":"result","path":"test.ts","status":"skip","message":"skip"}""");
        Expect(200d / 3);
        Event("""{"type":"file","path":"cm.mp4"}""");
        Event("""{"type":"cm_progress","percent":50,"message":"CM"}""");
        Expect(100 * 2.5 / 3);
        Event("""{"type":"result","path":"cm.mp4","status":"error","message":"error"}""");
        Expect(100);
        // Exercise the shell COM interface without showing or changing any running converter.
        using var taskbar = new TaskbarProgress();
        taskbar.ButtonCreated(); taskbar.Update(form.Handle, true, 50); taskbar.Update(form.Handle, false, 0);
        Console.WriteLine("PASS: overall progress, MP4/CM weighting, monotonic progress, results, and shell COM calls");
    }
}
