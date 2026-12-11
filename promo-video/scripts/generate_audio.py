import asyncio
import json
import math
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPO_ROOT = ROOT.parent
FFMPEG_BIN = REPO_ROOT / "addons" / "ffmpeg" / "tools" / "ffmpeg.exe"
FFPROBE_BIN = REPO_ROOT / "addons" / "ffmpeg" / "tools" / "ffprobe.exe"
SCRIPT_PATH = ROOT / "script.json"
TMP_DIR = ROOT / "tmp_audio"
OUT_AUDIO = ROOT / "public" / "audio" / "narration.mp3"
OUT_TIMELINE = ROOT / "src" / "generated" / "timeline.json"


def require_tools() -> None:
    if not FFMPEG_BIN.exists():
        raise FileNotFoundError(f"ffmpeg.exe not found at {FFMPEG_BIN}")
    if not FFPROBE_BIN.exists():
        raise FileNotFoundError(f"ffprobe.exe not found at {FFPROBE_BIN}")


async def synth_edge_tts_clip(text: str, out_mp3: Path, voice: str, rate: str) -> None:
    import edge_tts

    communicate = edge_tts.Communicate(text=text, voice=voice, rate=rate)
    await communicate.save(str(out_mp3))


def synth_sapi_clip(text: str, out_mp3: Path) -> None:
    tmp_wav = out_mp3.with_suffix(".wav")
    escaped_text = text.replace("'", "''")
    escaped_wav = str(tmp_wav).replace("'", "''")
    ps_script = (
        "Add-Type -AssemblyName System.Speech; "
        "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer; "
        "$zh = $s.GetInstalledVoices() | Where-Object { $_.VoiceInfo.Culture.Name -like 'zh*' } | Select-Object -First 1; "
        "if ($zh) { $s.SelectVoice($zh.VoiceInfo.Name) }; "
        "$s.Rate = 2; "
        f"$s.SetOutputToWaveFile('{escaped_wav}'); "
        f"$s.Speak('{escaped_text}'); "
        "$s.Dispose();"
    )
    subprocess.run(
        ["powershell", "-NoProfile", "-Command", ps_script],
        check=True,
        capture_output=True,
        text=True,
    )
    subprocess.run(
        [
            str(FFMPEG_BIN),
            "-y",
            "-i",
            str(tmp_wav),
            "-ar",
            "44100",
            "-ac",
            "2",
            "-b:a",
            "192k",
            str(out_mp3),
        ],
        check=True,
        capture_output=True,
    )


def probe_duration_sec(media_path: Path) -> float:
    res = subprocess.run(
        [
            str(FFPROBE_BIN),
            "-v",
            "error",
            "-show_entries",
            "format=duration",
            "-of",
            "default=noprint_wrappers=1:nokey=1",
            str(media_path),
        ],
        check=True,
        capture_output=True,
        text=True,
    )
    return float(res.stdout.strip())


def make_silence_wav(duration_sec: float, out_wav: Path) -> None:
    subprocess.run(
        [
            str(FFMPEG_BIN),
            "-y",
            "-f",
            "lavfi",
            "-i",
            "anullsrc=r=44100:cl=stereo",
            "-t",
            f"{duration_sec:.4f}",
            str(out_wav),
        ],
        check=True,
        capture_output=True,
    )


async def synthesize_all_lines(
    script: dict,
) -> tuple[str, list[tuple[int, int, str, Path, float]]]:
    voice = script.get("voice", "zh-CN-YunxiNeural")
    rate = script.get("rate", "+8%")
    clips: list[tuple[int, int, str, Path, float]] = []
    backend = "edge-tts"

    use_sapi = False
    try:
        import edge_tts  # noqa: F401
    except ImportError:
        use_sapi = True
        backend = "windows-sapi"

    for s_idx, scene in enumerate(script["scenes"]):
        for l_idx, text in enumerate(scene["lines"]):
            clip_path = TMP_DIR / f"s{s_idx:02d}_l{l_idx:02d}.mp3"
            if not use_sapi:
                try:
                    await synth_edge_tts_clip(text, clip_path, voice, rate)
                except Exception as exc:
                    print(
                        f"[TTS] edge-tts failed ({exc}); falling back to Windows SAPI.",
                        file=sys.stderr,
                    )
                    use_sapi = True
                    backend = "windows-sapi"
            if use_sapi:
                synth_sapi_clip(text, clip_path)

            dur = probe_duration_sec(clip_path)
            clips.append((s_idx, l_idx, text, clip_path, dur))
    return backend, clips


def build_audio_and_timeline(
    script: dict, clips: list[tuple[int, int, str, Path, float]]
) -> dict:
    fps = int(script.get("fps", 30))
    gap_line = float(script.get("gapBetweenLinesSec", 0.16))
    gap_scene = float(script.get("gapBetweenScenesSec", 0.42))
    trailing_pad = float(script.get("trailingPadSec", 0.6))

    sil_line = TMP_DIR / "sil_line.wav"
    sil_scene = TMP_DIR / "sil_scene.wav"
    sil_pad = TMP_DIR / "sil_pad.wav"
    make_silence_wav(gap_line, sil_line)
    make_silence_wav(gap_scene, sil_scene)
    make_silence_wav(trailing_pad, sil_pad)

    sil_line_dur = probe_duration_sec(sil_line)
    sil_scene_dur = probe_duration_sec(sil_scene)
    sil_pad_dur = probe_duration_sec(sil_pad)

    # Group clips by scene
    scene_clips: dict[int, list[tuple[int, str, Path, float]]] = {}
    for s_idx, l_idx, text, path, dur in clips:
        scene_clips.setdefault(s_idx, []).append((l_idx, text, path, dur))

    concat_inputs: list[Path] = []
    scenes_out = []
    subtitles_out = []
    cursor_sec = 0.0

    for s_idx, scene in enumerate(script["scenes"]):
        items = scene_clips.get(s_idx, [])
        scene_start_sec = cursor_sec
        lines_out = []

        for idx_in_scene, (_l_idx, text, clip_path, dur) in enumerate(items):
            line_start_sec = cursor_sec
            concat_inputs.append(clip_path)
            cursor_sec += dur
            line_end_sec = cursor_sec

            start_frame = round(line_start_sec * fps)
            end_frame = max(start_frame + 1, round(line_end_sec * fps))

            lines_out.append(
                {
                    "text": text,
                    "startFrame": start_frame,
                    "endFrame": end_frame,
                }
            )
            subtitles_out.append(
                {
                    "text": text,
                    "startFrame": start_frame,
                    "endFrame": end_frame,
                }
            )

            if idx_in_scene < len(items) - 1:
                concat_inputs.append(sil_line)
                cursor_sec += sil_line_dur

        if s_idx < len(script["scenes"]) - 1:
            concat_inputs.append(sil_scene)
            cursor_sec += sil_scene_dur
        else:
            concat_inputs.append(sil_pad)
            cursor_sec += sil_pad_dur

        scene_end_sec = cursor_sec
        s_start_frame = round(scene_start_sec * fps)
        s_end_frame = round(scene_end_sec * fps)
        scenes_out.append(
            {
                "id": scene["id"],
                "chapterNum": scene.get("chapterNum", ""),
                "chapterTitle": scene.get("chapterTitle", ""),
                "camera": scene["camera"],
                "startFrame": s_start_frame,
                "endFrame": s_end_frame,
                "durationInFrames": max(1, s_end_frame - s_start_frame),
                "lines": lines_out,
            }
        )

    # Concatenate all audio inputs via filter_complex to avoid MP3 frame drift
    OUT_AUDIO.parent.mkdir(parents=True, exist_ok=True)
    cmd = [str(FFMPEG_BIN), "-y"]
    for inp in concat_inputs:
        cmd.extend(["-i", str(inp)])
    filter_streams = "".join(
        f"[{i}:a]aformat=sample_fmts=fltp:sample_rates=44100:channel_layouts=stereo[a{i}];"
        for i in range(len(concat_inputs))
    )
    concat_refs = "".join(f"[a{i}]" for i in range(len(concat_inputs)))
    filter_complex = f"{filter_streams}{concat_refs}concat=n={len(concat_inputs)}:v=0:a=1[outa]"
    cmd.extend(
        [
            "-filter_complex",
            filter_complex,
            "-map",
            "[outa]",
            "-c:a",
            "libmp3lame",
            "-b:a",
            "192k",
            str(OUT_AUDIO),
        ]
    )
    subprocess.run(cmd, check=True, capture_output=True)

    actual_audio_sec = probe_duration_sec(OUT_AUDIO)
    total_frames = max(
        scenes_out[-1]["endFrame"] if scenes_out else 1,
        math.ceil(actual_audio_sec * fps),
    )
    if scenes_out:
        scenes_out[-1]["endFrame"] = total_frames
        scenes_out[-1]["durationInFrames"] = (
            total_frames - scenes_out[-1]["startFrame"]
        )

    timeline = {
        "title": script.get("title", "CV10 VR Player"),
        "fps": fps,
        "totalDurationInFrames": total_frames,
        "durationSec": round(actual_audio_sec, 3),
        "scenes": scenes_out,
        "subtitles": subtitles_out,
    }
    OUT_TIMELINE.parent.mkdir(parents=True, exist_ok=True)
    OUT_TIMELINE.write_text(
        json.dumps(timeline, ensure_ascii=False, indent=2), encoding="utf-8"
    )
    return timeline


def main() -> None:
    require_tools()
    if TMP_DIR.exists():
        shutil.rmtree(TMP_DIR)
    TMP_DIR.mkdir(parents=True, exist_ok=True)

    script = json.loads(SCRIPT_PATH.read_text(encoding="utf-8"))
    backend, clips = asyncio.run(synthesize_all_lines(script))
    timeline = build_audio_and_timeline(script, clips)
    print(
        f"[OK] TTS backend={backend}, duration={timeline['durationSec']}s, "
        f"frames={timeline['totalDurationInFrames']}@{timeline['fps']}fps"
    )
    print(f"[OK] Audio -> {OUT_AUDIO}")
    print(f"[OK] Timeline -> {OUT_TIMELINE}")


if __name__ == "__main__":
    main()
