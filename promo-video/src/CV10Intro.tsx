import React from 'react';
import { Audio, staticFile } from 'remotion';
import timelineJson from './generated/timeline.json';
import { PaperCanvas } from './components/PaperCanvas';
import { SceneArchitecture } from './components/SceneArchitecture';
import { SceneLibrary3D } from './components/SceneLibrary3D';
import { SceneOutro } from './components/SceneOutro';
import { SceneHook } from './components/SceneHook';
import { HudOverlays } from './components/HudOverlays';
import { TimelineData } from './types';

export const CV10Intro: React.FC = () => {
  const timeline = timelineJson as TimelineData;
  const hookScene = timeline.scenes.find((s) => s.id === 'hook');
  const archScene = timeline.scenes.find((s) => s.id === 'architecture');
  const libScene = timeline.scenes.find((s) => s.id === 'library_3d');
  const outroScene = timeline.scenes.find((s) => s.id === 'outro');

  return (
    <div style={{ position: 'relative', width: 1920, height: 1080, overflow: 'hidden' }}>
      <Audio src={staticFile('audio/narration.mp3')} />

      <PaperCanvas scenes={timeline.scenes}>
        {archScene && <SceneArchitecture scene={archScene} />}
        {libScene && <SceneLibrary3D scene={libScene} />}
        {outroScene && <SceneOutro scene={outroScene} />}
      </PaperCanvas>

      {hookScene && <SceneHook scene={hookScene} />}

      <HudOverlays scenes={timeline.scenes} subtitles={timeline.subtitles} />
    </div>
  );
};
