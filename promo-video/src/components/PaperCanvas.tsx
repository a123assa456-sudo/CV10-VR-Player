import React from 'react';
import { Easing, interpolate, useCurrentFrame } from 'remotion';
import { THEME } from '../theme';
import { SceneTiming } from '../types';

interface PaperCanvasProps {
  scenes: SceneTiming[];
  children: React.ReactNode;
}

export const PaperCanvas: React.FC<PaperCanvasProps> = ({ scenes, children }) => {
  const frame = useCurrentFrame();

  // Compute smooth camera interpolation across scenes with a 24-frame pan/zoom transition at each boundary
  let camX = scenes[0]?.camera.x ?? 960;
  let camY = scenes[0]?.camera.y ?? 560;
  let camZoom = scenes[0]?.camera.zoom ?? 1;

  for (let i = 1; i < scenes.length; i++) {
    const prev = scenes[i - 1].camera;
    const curr = scenes[i].camera;
    const transitionStart = Math.max(0, scenes[i].startFrame - 8);
    const transitionEnd = scenes[i].startFrame + 20;

    if (frame >= transitionStart) {
      const t = interpolate(frame, [transitionStart, transitionEnd], [0, 1], {
        extrapolateLeft: 'clamp',
        extrapolateRight: 'clamp',
        easing: Easing.inOut(Easing.cubic),
      });
      camX = prev.x + (curr.x - prev.x) * t;
      camY = prev.y + (curr.y - prev.y) * t;
      camZoom = prev.zoom + (curr.zoom - prev.zoom) * t;
    }
  }

  const translateX = 960 - camX * camZoom;
  const translateY = 540 - camY * camZoom;

  return (
    <div
      style={{
        position: 'absolute',
        inset: 0,
        overflow: 'hidden',
        backgroundColor: THEME.paperBg,
        fontFamily: THEME.fontFamily,
      }}
    >
      <div
        style={{
          position: 'absolute',
          left: 0,
          top: 0,
          width: 3840,
          height: 2300,
          transformOrigin: '0 0',
          transform: `translate(${translateX}px, ${translateY}px) scale(${camZoom})`,
          backgroundColor: THEME.paperBg,
          backgroundImage: `
            radial-gradient(rgba(30, 36, 43, 0.04) 1px, transparent 1px),
            linear-gradient(to right, ${THEME.paperGrid} 1px, transparent 1px),
            linear-gradient(to bottom, ${THEME.paperGrid} 1px, transparent 1px),
            radial-gradient(circle at 25% 25%, rgba(217, 155, 38, 0.05) 0%, transparent 55%),
            radial-gradient(circle at 75% 70%, rgba(42, 123, 118, 0.05) 0%, transparent 55%)
          `,
          backgroundSize: '24px 24px, 80px 80px, 80px 80px, 100% 100%, 100% 100%',
        }}
      >
        {/* Connecting spatial flow pathways between canvas zones */}
        <svg
          width={3840}
          height={2300}
          style={{
            position: 'absolute',
            inset: 0,
            pointerEvents: 'none',
          }}
        >
          <path
            d="M 1760 560 C 1860 560, 1880 600, 1990 600"
            fill="none"
            stroke={THEME.inkMuted}
            strokeWidth={3.5}
            strokeDasharray="12 10"
            opacity={0.45}
          />
          <circle cx={1760} cy={560} r={7} fill={THEME.gold} />
          <circle cx={1990} cy={600} r={7} fill={THEME.teal} />

          <path
            d="M 2780 960 C 2780 1120, 2320 1080, 2240 1170"
            fill="none"
            stroke={THEME.inkMuted}
            strokeWidth={3.5}
            strokeDasharray="12 10"
            opacity={0.45}
          />
          <circle cx={2780} cy={960} r={7} fill={THEME.teal} />
          <circle cx={2240} cy={1170} r={7} fill={THEME.coral} />
        </svg>

        {children}
      </div>
    </div>
  );
};
