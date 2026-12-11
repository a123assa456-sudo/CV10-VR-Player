import React from 'react';
import { interpolate, spring, useCurrentFrame, useVideoConfig } from 'remotion';
import { THEME } from '../theme';
import { SceneTiming, SubtitleCue } from '../types';

interface HudOverlaysProps {
  scenes: SceneTiming[];
  subtitles: SubtitleCue[];
}

export const HudOverlays: React.FC<HudOverlaysProps> = ({ scenes, subtitles }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const currentScene = scenes.find(
    (s) => frame >= s.startFrame && frame < s.endFrame
  );
  const activeSubtitle = subtitles.find(
    (sub) => frame >= sub.startFrame && frame <= sub.endFrame
  );

  const showChapter =
    currentScene && currentScene.chapterNum && currentScene.chapterTitle;

  const badgeAnim = currentScene
    ? spring({
        frame: frame - currentScene.startFrame,
        fps,
        config: { damping: 16, stiffness: 140 },
      })
    : 0;

  const subAnim = activeSubtitle
    ? interpolate(
        frame - activeSubtitle.startFrame,
        [0, 4],
        [0.4, 1],
        { extrapolateRight: 'clamp' }
      )
    : 0;

  return (
    <div
      style={{
        position: 'absolute',
        inset: 0,
        pointerEvents: 'none',
        fontFamily: THEME.fontFamily,
      }}
    >
      {/* Top-left persistent chapter badge (一图财经 signature style) */}
      {showChapter && currentScene && (
        <div
          style={{
            position: 'absolute',
            top: 40,
            left: 52,
            display: 'flex',
            alignItems: 'center',
            gap: 14,
            opacity: badgeAnim,
            transform: `translateX(${(1 - badgeAnim) * -20}px)`,
            background: 'rgba(252, 249, 242, 0.92)',
            border: `2px solid ${THEME.ink}`,
            borderRadius: 999,
            padding: '8px 24px 8px 10px',
            boxShadow: '0 6px 18px rgba(30, 36, 43, 0.12)',
          }}
        >
          <div
            style={{
              width: 40,
              height: 40,
              borderRadius: '50%',
              backgroundColor: THEME.ink,
              color: '#FFFFFF',
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center',
              fontSize: 22,
              fontWeight: 900,
            }}
          >
            {currentScene.chapterNum}
          </div>
          <div
            style={{
              color: THEME.ink,
              fontSize: 24,
              fontWeight: 800,
              letterSpacing: 0.5,
            }}
          >
            {currentScene.chapterTitle}
          </div>
        </div>
      )}

      {/* Top-right subtle watermark */}
      <div
        style={{
          position: 'absolute',
          top: 46,
          right: 54,
          fontSize: 20,
          fontWeight: 700,
          color: currentScene?.id === 'hook' ? 'rgba(255,255,255,0.45)' : 'rgba(30,36,43,0.42)',
          letterSpacing: 1,
        }}
      >
        CV10 VR Player · 开源演示
      </div>

      {/* Bottom-center high-contrast single-line yellow subtitle with thick black outline */}
      {activeSubtitle && (
        <div
          style={{
            position: 'absolute',
            left: 90,
            right: 90,
            bottom: 46,
            display: 'flex',
            justifyContent: 'center',
            opacity: subAnim,
          }}
        >
          <div
            style={{
              color: THEME.subtitleYellow,
              fontSize: 42,
              fontWeight: 900,
              lineHeight: 1.25,
              textAlign: 'center',
              letterSpacing: 0.6,
              WebkitTextStroke: '7px #111111',
              paintOrder: 'stroke fill',
              textShadow:
                '0 3px 0 #111111, 2px 2px 0 #111111, -2px 2px 0 #111111, 0 6px 14px rgba(0,0,0,0.45)',
            }}
          >
            {activeSubtitle.text}
          </div>
        </div>
      )}
    </div>
  );
};
