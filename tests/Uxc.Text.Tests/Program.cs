using Uxc.Core.Errors;
using Uxc.Text.Ocr;
using Uxc.Text.Tests.Ocr;

namespace Uxc.Text.Tests;

/// <summary>
/// The test assembly's entry point, for tests that need a second process (the test host never calls it):
/// <list type="bullet">
/// <item><c>ocr-dump</c>: recognise the golden mock-ups and print <see cref="OcrFixture.DumpAll"/> (exit 0).</item>
/// <item><c>ocr-start</c>: start the recognizer and print its version (exit 0), or a refusal (its exit code).</item>
/// </list>
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        try
        {
            using TesseractRecognizer recognizer = new(OcrFixture.Traineddata);
            switch (args.FirstOrDefault())
            {
                case "ocr-dump":
                    Console.Out.Write(OcrFixture.DumpAll(recognizer));
                    return 0;
                case "ocr-start":
                    Console.Out.WriteLine(recognizer.Version);
                    return 0;
                default:
                    Console.Error.WriteLine("usage: ocr-dump | ocr-start");
                    return 4;
            }
        }
        catch (UxcRefusal refusal)
        {
            Console.Error.WriteLine(refusal.Message);
            return (int)refusal.ExitCode;
        }
    }
}
