export interface CameraTarget {
  x: number;
  y: number;
  zoom: number;
}

export interface LineTiming {
  text: string;
  startFrame: number;
  endFrame: number;
}

export interface SceneTiming {
  id: 'hook' | 'architecture' | 'library_3d' | 'outro' | string;
  chapterNum: string;
  chapterTitle: string;
  camera: CameraTarget;
  startFrame: number;
  endFrame: number;
  durationInFrames: number;
  lines: LineTiming[];
}

export interface SubtitleCue {
  text: string;
  startFrame: number;
  endFrame: number;
}

export interface TimelineData {
  title: string;
  fps: number;
  totalDurationInFrames: number;
  durationSec: number;
  scenes: SceneTiming[];
  subtitles: SubtitleCue[];
}
