import React from 'react';
import { Composition } from 'remotion';
import timelineJson from './generated/timeline.json';
import { CV10Intro } from './CV10Intro';
import { TimelineData } from './types';

export const RemotionRoot: React.FC = () => {
  const timeline = timelineJson as TimelineData;

  return (
    <Composition
      id="CV10Intro"
      component={CV10Intro}
      durationInFrames={timeline.totalDurationInFrames}
      fps={timeline.fps}
      width={1920}
      height={1080}
    />
  );
};
