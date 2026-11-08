using System;
using System.IO;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;

/// <summary>
/// Connects the in-game "REC VR" button (VRRecording) to Unity Recorder.
/// Records the VR POV render texture to H.264 MP4 at up to 30 fps (variable frame
/// rate, so recording never slows the game down).
/// </summary>
[InitializeOnLoad]
static class VRRecorderBridge
{
    static RecorderController controller;

    static VRRecorderBridge()
    {
        VRRecording.StartRequested = Start;
        VRRecording.StopRequested = Stop;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.ExitingPlayMode) Stop(null);
        };
    }

    public static string Folder
    {
        get
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var videos = Application.platform == RuntimePlatform.OSXEditor
                ? Path.Combine(home, "Movies")
                : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if (string.IsNullOrEmpty(videos)) videos = Path.Combine(home, "Videos");
            return Path.Combine(videos, "VR Room Recordings");
        }
    }

    static void Start(VRRecording rec)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, "VR_POV_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));

            var movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name = "VR POV";
            movie.Enabled = true;
            movie.EncoderSettings = new CoreEncoderSettings
            {
                Codec = CoreEncoderSettings.OutputCodec.MP4,
                EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.High
            };
            movie.ImageInputSettings = new RenderTextureInputSettings { RenderTexture = rec.Target };
            movie.AudioInputSettings.PreserveAudio = false;
            movie.OutputFile = file; // ".mp4" is added by the Recorder

            var settings = ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRatePlayback = FrameRatePlayback.Variable;
            settings.FrameRate = 30;
            settings.CapFrameRate = true;

            controller = new RecorderController(settings);
            controller.PrepareRecording();
            rec.IsRecording = controller.StartRecording();
            rec.CurrentFile = file + ".mp4";
            if (rec.IsRecording) Debug.Log("[VR Recording] started → " + rec.CurrentFile);
            else rec.Say("Recording could not start (see Console)");
        }
        catch (Exception e)
        {
            Debug.LogError("[VR Recording] could not start: " + e.Message);
            rec.IsRecording = false;
            rec.Say("Recording could not start (see Console)");
        }
    }

    static void Stop(VRRecording rec)
    {
        if (controller == null) return;
        if (controller.IsRecording()) controller.StopRecording();
        controller = null;
        if (rec) Debug.Log("[VR Recording] saved → " + rec.CurrentFile);
    }
}
