import React from 'react';
import { interpolate, spring, useCurrentFrame, useVideoConfig } from 'remotion';
import { THEME } from '../theme';
import { SceneTiming } from '../types';

interface SceneLibrary3DProps {
  scene: SceneTiming;
}

export const SceneLibrary3D: React.FC<SceneLibrary3DProps> = ({ scene }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const l0 = scene.lines[0]?.startFrame ?? scene.startFrame;
  const l1 = scene.lines[1]?.startFrame ?? scene.startFrame + 35;
  const l2 = scene.lines[2]?.startFrame ?? scene.startFrame + 80;
  const l3 = scene.lines[3]?.startFrame ?? scene.startFrame + 130;

  const leftPanelIn = spring({ frame: frame - l0, fps, config: { damping: 16, stiffness: 120 } });
  const resumeIn = spring({ frame: frame - l1, fps, config: { damping: 14, stiffness: 130 } });
  const rightPanelIn = spring({ frame: frame - l2, fps, config: { damping: 16, stiffness: 120 } });
  const swapIn = spring({ frame: frame - l3, fps, config: { damping: 12, stiffness: 150 } });

  // Animated big-number counter (waffle + metric signature style)
  const formatCount = Math.round(
    interpolate(frame, [l2, l2 + 32], [0, 5], {
      extrapolateLeft: 'clamp',
      extrapolateRight: 'clamp',
    })
  );

  // Waffle grid: 20 cells representing local library + decoder + projection capabilities
  const activeWaffleCells = Math.round(
    interpolate(frame, [l0 + 8, l2 + 36], [0, 20], {
      extrapolateLeft: 'clamp',
      extrapolateRight: 'clamp',
    })
  );

  const projectionModes = [
    { name: '平面单目', tag: 'Flat' },
    { name: '180° 半球', tag: 'VR180' },
    { name: '360° 全景', tag: 'Equirect / EAC' },
    { name: '左右 3D', tag: 'SBS' },
    { name: '上下 3D', tag: 'TB' },
  ];

  const mockThumbs = [
    { title: '东京街头 180_SBS.mp4', badge: '180° 3D', color: '#395A7F' },
    { title: '星空纪录片 360.mp4', badge: '360°', color: '#2E6F68' },
    { title: '演示样片_TB.mp4', badge: '上下 3D', color: '#7D4E57' },
    { title: '电影片段.mp4', badge: '平面', color: '#58606E' },
    { title: '无人机航拍_360.mp4', badge: '360°', color: '#4B634E' },
    { title: '自然探索_SBS.mp4', badge: '左右 3D', color: '#6E5B3E' },
    { title: '全景演唱会.mp4', badge: '180°', color: '#4E547A' },
    { title: '测试素材.mkv', badge: 'H.264', color: '#3F4B56' },
  ];

  return (
    <div
      style={{
        position: 'absolute',
        left: 1970,
        top: 220,
        width: 1620,
        height: 760,
        display: 'flex',
        gap: 36,
        fontFamily: THEME.fontFamily,
      }}
    >
      {/* Left: 4-column widescreen library mockup card */}
      <div
        style={{
          flex: 1.15,
          opacity: leftPanelIn,
          transform: `translateY(${(1 - leftPanelIn) * 28}px)`,
          backgroundColor: THEME.paperCard,
          border: `3px solid ${THEME.ink}`,
          borderRadius: 24,
          padding: '28px 32px',
          boxShadow: '0 16px 36px rgba(30, 36, 43, 0.1)',
          display: 'flex',
          flexDirection: 'column',
          justifyContent: 'space-between',
        }}
      >
        <div>
          <div
            style={{
              display: 'flex',
              justifyContent: 'space-between',
              alignItems: 'center',
              marginBottom: 18,
            }}
          >
            <div>
              <div style={{ fontSize: 17, fontWeight: 800, color: THEME.teal }}>
                WIDESCREEN VIDEO LIBRARY
              </div>
              <div style={{ fontSize: 32, fontWeight: 900, color: THEME.ink }}>
                4 列宽屏视频库 · 本地封面缓存
              </div>
            </div>
            <div style={{ display: 'flex', gap: 10 }}>
              <span
                style={{
                  backgroundColor: THEME.ink,
                  color: '#FFFFFF',
                  padding: '8px 16px',
                  borderRadius: 10,
                  fontSize: 18,
                  fontWeight: 700,
                }}
              >
                全部影片
              </span>
              <span
                style={{
                  backgroundColor: THEME.paperBg,
                  color: THEME.ink,
                  border: `2px solid ${THEME.paperBorder}`,
                  padding: '8px 16px',
                  borderRadius: 10,
                  fontSize: 18,
                  fontWeight: 700,
                }}
              >
                文件夹
              </span>
            </div>
          </div>

          {/* 4-column grid matching library_browser.gd COLUMNS := 4 */}
          <div
            style={{
              display: 'grid',
              gridTemplateColumns: 'repeat(4, 1fr)',
              gap: 14,
              backgroundColor: '#20262E',
              padding: 18,
              borderRadius: 16,
            }}
          >
            {mockThumbs.map((item, idx) => {
              const tileAnim = spring({
                frame: frame - (l0 + 10 + idx * 3),
                fps,
                config: { damping: 14, stiffness: 150 },
              });
              return (
                <div
                  key={item.title}
                  style={{
                    opacity: tileAnim,
                    transform: `scale(${0.88 + 0.12 * tileAnim})`,
                    backgroundColor: '#2D3540',
                    borderRadius: 10,
                    overflow: 'hidden',
                    border: idx === 0 ? `2px solid ${THEME.gold}` : '1px solid #3D4856',
                  }}
                >
                  <div
                    style={{
                      height: 82,
                      background: `linear-gradient(135deg, ${item.color}, #181D24)`,
                      position: 'relative',
                      padding: 8,
                    }}
                  >
                    <span
                      style={{
                        backgroundColor: 'rgba(18, 22, 28, 0.85)',
                        color: THEME.subtitleYellow,
                        fontSize: 13,
                        fontWeight: 800,
                        padding: '2px 8px',
                        borderRadius: 5,
                      }}
                    >
                      {item.badge}
                    </span>
                  </div>
                  <div
                    style={{
                      padding: '8px 10px',
                      color: '#E5EAF0',
                      fontSize: 14,
                      fontWeight: 600,
                      whiteSpace: 'nowrap',
                      overflow: 'hidden',
                      textOverflow: 'ellipsis',
                    }}
                  >
                    {item.title}
                  </div>
                </div>
              );
            })}
          </div>
        </div>

        {/* Resume playback bar */}
        <div
          style={{
            opacity: resumeIn,
            transform: `translateY(${(1 - resumeIn) * 18}px)`,
            marginTop: 20,
            backgroundColor: THEME.goldSoft,
            border: `2px solid ${THEME.gold}`,
            borderRadius: 16,
            padding: '16px 22px',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
          }}
        >
          <div>
            <div style={{ fontSize: 22, fontWeight: 900, color: THEME.ink }}>
              ▶ 继续观看：自动恢复进度 + 手动投影设置
            </div>
            <div style={{ fontSize: 17, color: THEME.inkMuted, marginTop: 4 }}>
              FFmpeg 6.1 后台逐个生成缩略图并缓存，下次打开秒载入
            </div>
          </div>
          <div
            style={{
              backgroundColor: THEME.ink,
              color: THEME.subtitleYellow,
              fontFamily: THEME.monoFamily,
              fontSize: 20,
              fontWeight: 800,
              padding: '8px 16px',
              borderRadius: 10,
            }}
          >
            08:42 / 18:55
          </div>
        </div>
      </div>

      {/* Right: Dynamic chart & waffle visualization + 3D mode pills */}
      <div
        style={{
          flex: 0.85,
          opacity: rightPanelIn,
          transform: `translateY(${(1 - rightPanelIn) * 28}px)`,
          backgroundColor: THEME.slateDark,
          borderRadius: 24,
          padding: '30px 34px',
          border: `3px solid ${THEME.ink}`,
          boxShadow: '0 16px 36px rgba(30, 36, 43, 0.16)',
          display: 'flex',
          flexDirection: 'column',
          justifyContent: 'space-between',
          color: '#FFFFFF',
        }}
      >
        {/* Top big counter + waffle grid (signature 一图财经 data viz) */}
        <div
          style={{
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            borderBottom: '1px solid rgba(255,255,255,0.14)',
            paddingBottom: 22,
          }}
        >
          <div>
            <div style={{ fontSize: 17, color: '#9FB0C2', fontWeight: 700 }}>
              智能格式解析引擎
            </div>
            <div style={{ display: 'flex', alignItems: 'baseline', gap: 10, marginTop: 4 }}>
              <span
                style={{
                  fontSize: 66,
                  fontWeight: 900,
                  color: THEME.subtitleYellow,
                  lineHeight: 1,
                  fontFamily: THEME.monoFamily,
                }}
              >
                {formatCount}
              </span>
              <span style={{ fontSize: 24, fontWeight: 800, color: '#F5F0E6' }}>
                种投影 / 立体自动识别
              </span>
            </div>
          </div>

          {/* 5x4 Waffle grid */}
          <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'flex-end' }}>
            <div
              style={{
                display: 'grid',
                gridTemplateColumns: 'repeat(5, 18px)',
                gap: 6,
              }}
            >
              {Array.from({ length: 20 }).map((_, idx) => {
                const filled = idx < activeWaffleCells;
                return (
                  <div
                    key={idx}
                    style={{
                      width: 18,
                      height: 18,
                      borderRadius: 4,
                      backgroundColor: filled
                        ? idx >= 15
                          ? THEME.gold
                          : THEME.teal
                        : 'rgba(255,255,255,0.12)',
                    }}
                  />
                );
              })}
            </div>
            <div style={{ fontSize: 14, color: '#9FB0C2', marginTop: 8 }}>
              ■ 每格 = 一项解析 / 缓存能力
            </div>
          </div>
        </div>

        {/* 5 Projection mode pills */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: 12, marginTop: 18 }}>
          {projectionModes.map((mode, idx) => {
            const pAnim = spring({
              frame: frame - (l2 + 6 + idx * 5),
              fps,
              config: { damping: 14, stiffness: 150 },
            });
            return (
              <div
                key={mode.name}
                style={{
                  opacity: pAnim,
                  transform: `translateX(${(1 - pAnim) * 24}px)`,
                  backgroundColor: THEME.slateMid,
                  borderLeft: `6px solid ${idx >= 3 ? THEME.gold : THEME.teal}`,
                  borderRadius: 12,
                  padding: '12px 18px',
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                }}
              >
                <span style={{ fontSize: 23, fontWeight: 800 }}>{mode.name}</span>
                <span
                  style={{
                    fontFamily: THEME.monoFamily,
                    fontSize: 16,
                    fontWeight: 700,
                    color: '#D4DEE8',
                    backgroundColor: 'rgba(0,0,0,0.28)',
                    padding: '4px 12px',
                    borderRadius: 999,
                  }}
                >
                  {mode.tag}
                </span>
              </div>
            );
          })}
        </div>

        {/* Swap eyes highlight callout */}
        <div
          style={{
            opacity: swapIn,
            transform: `scale(${0.92 + 0.08 * swapIn})`,
            marginTop: 18,
            backgroundColor: THEME.coral,
            borderRadius: 14,
            padding: '15px 20px',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
          }}
        >
          <span style={{ fontSize: 23, fontWeight: 900, color: '#FFFFFF' }}>
            ⇄ 遇到左右眼颠倒？
          </span>
          <span
            style={{
              backgroundColor: '#FFFFFF',
              color: THEME.coral,
              fontSize: 19,
              fontWeight: 900,
              padding: '5px 14px',
              borderRadius: 8,
            }}
          >
            一键「交换左右眼」
          </span>
        </div>
      </div>
    </div>
  );
};
