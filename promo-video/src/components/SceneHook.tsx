import React from 'react';
import { Easing, interpolate, spring, useCurrentFrame, useVideoConfig } from 'remotion';
import { THEME } from '../theme';
import { SceneTiming } from '../types';

interface SceneHookProps {
  scene: SceneTiming;
}

export const SceneHook: React.FC<SceneHookProps> = ({ scene }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const fadeOut = interpolate(
    frame,
    [scene.endFrame - 14, scene.endFrame + 4],
    [1, 0],
    {
      extrapolateLeft: 'clamp',
      extrapolateRight: 'clamp',
      easing: Easing.out(Easing.cubic),
    }
  );

  if (fadeOut <= 0.01) {
    return null;
  }

  const line0 = scene.lines[0]?.startFrame ?? 0;
  const line1 = scene.lines[1]?.startFrame ?? 35;
  const line2 = scene.lines[2]?.startFrame ?? 70;
  const line3 = scene.lines[3]?.startFrame ?? 120;

  const titleSpring = spring({
    frame: frame - line0,
    fps,
    config: { damping: 14, stiffness: 120 },
  });
  const pain1Spring = spring({
    frame: frame - line2,
    fps,
    config: { damping: 14, stiffness: 130 },
  });
  const pain2Spring = spring({
    frame: frame - (line2 + 16),
    fps,
    config: { damping: 14, stiffness: 130 },
  });
  const revealSpring = spring({
    frame: frame - line3,
    fps,
    config: { damping: 13, stiffness: 110 },
  });

  const floatY = Math.sin(frame / 14) * 6;
  const zoomScale = interpolate(frame, [0, scene.endFrame], [1, 1.06], {
    extrapolateRight: 'clamp',
  });

  return (
    <div
      style={{
        position: 'absolute',
        inset: 0,
        opacity: fadeOut,
        background: `radial-gradient(circle at 50% 42%, #242E3B 0%, ${THEME.darkBg} 72%)`,
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        justifyContent: 'center',
        fontFamily: THEME.fontFamily,
        overflow: 'hidden',
      }}
    >
      {/* Atmospheric subtle grid */}
      <div
        style={{
          position: 'absolute',
          inset: 0,
          transform: `scale(${zoomScale})`,
          backgroundImage:
            'linear-gradient(to right, rgba(255,255,255,0.04) 1px, transparent 1px), linear-gradient(to bottom, rgba(255,255,255,0.04) 1px, transparent 1px)',
          backgroundSize: '72px 72px',
        }}
      />

      {/* Minimalist VR Glass SVG illustration */}
      <div
        style={{
          transform: `translateY(${floatY}px) scale(${0.86 + 0.14 * titleSpring})`,
          opacity: titleSpring,
          marginBottom: 24,
          position: 'relative',
        }}
      >
        <svg width={340} height={150} viewBox="0 0 340 150">
          <defs>
            <linearGradient id="visorGrad" x1="0%" y1="0%" x2="100%" y2="100%">
              <stop offset="0%" stopColor="#354354" />
              <stop offset="100%" stopColor="#1A2029" />
            </linearGradient>
          </defs>
          {/* Temple arms */}
          <path d="M 35 64 L 78 52" stroke="#536377" strokeWidth="10" strokeLinecap="round" />
          <path d="M 305 64 L 262 52" stroke="#536377" strokeWidth="10" strokeLinecap="round" />
          {/* Sleek VR Glass frame */}
          <rect
            x="64"
            y="26"
            width="212"
            height="94"
            rx="34"
            fill="url(#visorGrad)"
            stroke="#7B8EA4"
            strokeWidth="3.5"
          />
          {/* Nose bridge cutout accent */}
          <path
            d="M 148 119 Q 170 96 192 119"
            fill={THEME.darkBg}
            stroke="#7B8EA4"
            strokeWidth="2.5"
          />
          {/* Left & Right Pancake lenses */}
          <ellipse cx="122" cy="71" rx="34" ry="24" fill="#0F141B" stroke={THEME.gold} strokeWidth="2.5" />
          <ellipse cx="218" cy="71" rx="34" ry="24" fill="#0F141B" stroke={THEME.gold} strokeWidth="2.5" />
          <circle cx="112" cy="64" r="6" fill="rgba(255,225,77,0.45)" />
          <circle cx="208" cy="64" r="6" fill="rgba(255,225,77,0.45)" />
        </svg>
      </div>

      {/* Main hook headline */}
      <div
        style={{
          color: '#F8F5EE',
          fontSize: 54,
          fontWeight: 800,
          letterSpacing: 1.5,
          opacity: titleSpring,
          transform: `translateY(${(1 - titleSpring) * 24}px)`,
          textAlign: 'center',
        }}
      >
        华为 VR 眼镜接电脑看片
        <span style={{ color: THEME.subtitleYellow, marginLeft: 14 }}>
          {frame >= line1 ? '，差在哪？' : ''}
        </span>
      </div>

      {/* Pain point cards */}
      <div
        style={{
          display: 'flex',
          gap: 28,
          marginTop: 34,
        }}
      >
        <div
          style={{
            opacity: pain1Spring,
            transform: `translateY(${(1 - pain1Spring) * 20}px)`,
            background: 'rgba(217, 78, 65, 0.16)',
            border: `2px solid ${THEME.coral}`,
            borderRadius: 14,
            padding: '16px 28px',
            color: '#FFD7D3',
            fontSize: 28,
            fontWeight: 700,
          }}
        >
          ✕ 缺定位手柄，菜单难操作
        </div>
        <div
          style={{
            opacity: pain2Spring,
            transform: `translateY(${(1 - pain2Spring) * 20}px)`,
            background: 'rgba(217, 78, 65, 0.16)',
            border: `2px solid ${THEME.coral}`,
            borderRadius: 14,
            padding: '16px 28px',
            color: '#FFD7D3',
            fontSize: 28,
            fontWeight: 700,
          }}
        >
          ✕ 180° / 360° / 3D 格式反复手调
        </div>
      </div>

      {/* Solution reveal banner */}
      <div
        style={{
          marginTop: 42,
          opacity: revealSpring,
          transform: `scale(${0.9 + 0.1 * revealSpring})`,
          background: THEME.gold,
          color: THEME.ink,
          borderRadius: 18,
          padding: '18px 42px',
          fontSize: 36,
          fontWeight: 900,
          boxShadow: '0 18px 40px rgba(0,0,0,0.45)',
          display: 'flex',
          alignItems: 'center',
          gap: 16,
        }}
      >
        <span
          style={{
            background: THEME.ink,
            color: THEME.subtitleYellow,
            padding: '4px 14px',
            borderRadius: 8,
            fontSize: 24,
          }}
        >
          开源解法
        </span>
        CV10 VR Player
      </div>
    </div>
  );
};
