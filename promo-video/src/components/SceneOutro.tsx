import React from 'react';
import { interpolate, spring, useCurrentFrame, useVideoConfig } from 'remotion';
import { THEME } from '../theme';
import { SceneTiming } from '../types';

interface SceneOutroProps {
  scene: SceneTiming;
}

export const SceneOutro: React.FC<SceneOutroProps> = ({ scene }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const l0 = scene.lines[0]?.startFrame ?? scene.startFrame;
  const l1 = scene.lines[1]?.startFrame ?? scene.startFrame + 45;
  const l2 = scene.lines[2]?.startFrame ?? scene.startFrame + 95;

  const stackIn = spring({ frame: frame - l0, fps, config: { damping: 16, stiffness: 120 } });
  const sizeIn = spring({ frame: frame - l1, fps, config: { damping: 14, stiffness: 130 } });
  const ctaIn = spring({ frame: frame - l2, fps, config: { damping: 13, stiffness: 130 } });

  const mbCounter = Math.round(
    interpolate(frame, [l1, l1 + 26], [0, 66], {
      extrapolateLeft: 'clamp',
      extrapolateRight: 'clamp',
    })
  );

  const techCards = [
    {
      title: 'Godot 4.4.1',
      sub: '轻量级跨端引擎 · 原生 OpenXR 渲染',
      badge: 'CORE ENGINE',
      color: THEME.teal,
    },
    {
      title: 'FFmpeg 6.1',
      sub: 'EIRTeam.FFmpeg 解码 · H.264 / VP8 / VP9',
      badge: 'MEDIA CODEC',
      color: THEME.gold,
    },
    {
      title: 'MIT 协议开源',
      sub: '代码透明 · 自由定制 · 社区免费使用',
      badge: 'OPEN SOURCE',
      color: THEME.coral,
    },
  ];

  return (
    <div
      style={{
        position: 'absolute',
        left: 1080,
        top: 1150,
        width: 1680,
        height: 780,
        display: 'flex',
        flexDirection: 'column',
        justifyContent: 'space-between',
        fontFamily: THEME.fontFamily,
      }}
    >
      {/* Top 3 tech stack & license cards */}
      <div style={{ display: 'flex', gap: 28 }}>
        {techCards.map((card, idx) => {
          const cardAnim = spring({
            frame: frame - (l0 + idx * 7),
            fps,
            config: { damping: 15, stiffness: 130 },
          });
          return (
            <div
              key={card.title}
              style={{
                flex: 1,
                opacity: cardAnim,
                transform: `translateY(${(1 - cardAnim) * 26}px)`,
                backgroundColor: THEME.paperCard,
                border: `3px solid ${THEME.ink}`,
                borderRadius: 22,
                padding: '28px 30px',
                boxShadow: '0 12px 26px rgba(30, 36, 43, 0.08)',
              }}
            >
              <span
                style={{
                  fontFamily: THEME.monoFamily,
                  fontSize: 15,
                  fontWeight: 800,
                  color: '#FFFFFF',
                  backgroundColor: card.color,
                  padding: '4px 12px',
                  borderRadius: 6,
                }}
              >
                {card.badge}
              </span>
              <div
                style={{
                  fontSize: 36,
                  fontWeight: 900,
                  color: THEME.ink,
                  marginTop: 16,
                  marginBottom: 8,
                }}
              >
                {card.title}
              </div>
              <div style={{ fontSize: 21, color: THEME.inkMuted, fontWeight: 600 }}>
                {card.sub}
              </div>
            </div>
          );
        })}
      </div>

      {/* Middle equation & installer size callout (一图财经 signature equation card) */}
      <div
        style={{
          opacity: sizeIn,
          transform: `translateY(${(1 - sizeIn) * 24}px)`,
          backgroundColor: THEME.slateDark,
          border: `3px solid ${THEME.ink}`,
          borderRadius: 24,
          padding: '32px 42px',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          boxShadow: '0 18px 40px rgba(30, 36, 43, 0.16)',
        }}
      >
        <div style={{ display: 'flex', alignItems: 'center', gap: 24 }}>
          <div style={{ textAlign: 'center' }}>
            <div style={{ fontSize: 17, color: '#9FB0C2', fontWeight: 700 }}>安装包体积</div>
            <div
              style={{
                fontFamily: THEME.monoFamily,
                fontSize: 64,
                fontWeight: 900,
                color: THEME.subtitleYellow,
                lineHeight: 1.05,
              }}
            >
              {mbCounter}
              <span style={{ fontSize: 28, marginLeft: 4 }}>MB</span>
            </div>
          </div>

          <div style={{ width: 2, height: 82, backgroundColor: 'rgba(255,255,255,0.18)' }} />

          <div style={{ display: 'flex', alignItems: 'center', gap: 16, flexWrap: 'wrap' }}>
            <span
              style={{
                backgroundColor: THEME.slateMid,
                border: '2px solid #536478',
                color: '#FFFFFF',
                fontSize: 24,
                fontWeight: 800,
                padding: '12px 22px',
                borderRadius: 14,
              }}
            >
              拖入视频文件
            </span>
            <span style={{ color: THEME.gold, fontSize: 32, fontWeight: 900 }}>+</span>
            <span
              style={{
                backgroundColor: THEME.slateMid,
                border: '2px solid #536478',
                color: '#FFFFFF',
                fontSize: 24,
                fontWeight: 800,
                padding: '12px 22px',
                borderRadius: 14,
              }}
            >
              双击脚本启动
            </span>
            <span style={{ color: THEME.gold, fontSize: 32, fontWeight: 900 }}>=</span>
            <span
              style={{
                backgroundColor: THEME.gold,
                color: THEME.ink,
                fontSize: 26,
                fontWeight: 900,
                padding: '12px 26px',
                borderRadius: 14,
              }}
            >
              头显即刻开播
            </span>
          </div>
        </div>
      </div>

      {/* Bottom Bilibili CTA pill */}
      <div
        style={{
          opacity: ctaIn,
          transform: `scale(${0.92 + 0.08 * ctaIn})`,
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          backgroundColor: THEME.goldSoft,
          border: `3px solid ${THEME.ink}`,
          borderRadius: 20,
          padding: '22px 36px',
        }}
      >
        <div style={{ fontSize: 30, fontWeight: 900, color: THEME.ink }}>
          CV10 VR Player · 专为华为 VR Glass 打磨的本地播放器
        </div>
        <div
          style={{
            backgroundColor: THEME.coral,
            color: '#FFFFFF',
            fontSize: 26,
            fontWeight: 900,
            padding: '12px 30px',
            borderRadius: 999,
            boxShadow: '0 8px 20px rgba(217, 78, 65, 0.3)',
          }}
        >
          👍 点赞 · 🪙 投币 · ⭐ 收藏三连支持
        </div>
      </div>
    </div>
  );
};
