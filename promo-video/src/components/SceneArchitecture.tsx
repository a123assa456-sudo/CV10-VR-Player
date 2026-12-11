import React from 'react';
import { interpolate, spring, useCurrentFrame, useVideoConfig } from 'remotion';
import { THEME } from '../theme';
import { SceneTiming } from '../types';

interface SceneArchitectureProps {
  scene: SceneTiming;
}

export const SceneArchitecture: React.FC<SceneArchitectureProps> = ({ scene }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();

  const l0 = scene.lines[0]?.startFrame ?? scene.startFrame;
  const l1 = scene.lines[1]?.startFrame ?? scene.startFrame + 40;
  const l2 = scene.lines[2]?.startFrame ?? scene.startFrame + 85;
  const l3 = scene.lines[3]?.startFrame ?? scene.startFrame + 135;

  const boardIn = spring({ frame: frame - l0, fps, config: { damping: 16, stiffness: 120 } });
  const stampIn = spring({ frame: frame - l1, fps, config: { damping: 12, stiffness: 150 } });
  const card1In = spring({ frame: frame - l2, fps, config: { damping: 15, stiffness: 130 } });
  const card2In = spring({ frame: frame - l3, fps, config: { damping: 15, stiffness: 130 } });
  const card3In = spring({ frame: frame - (l3 + 14), fps, config: { damping: 15, stiffness: 130 } });

  const dashOffset = -(frame * 1.4) % 24;

  const pipelineNodes = [
    { label: '华为 VR Glass', sub: 'USB-C 直连 PC', badge: '显示端' },
    { label: 'NOLO HOME', sub: '驱动 & 空间桥接', badge: '设备层' },
    { label: 'SteamVR OpenXR', sub: '标准运行时输出', badge: '渲染链' },
    { label: 'CV10 VR Player', sub: '直接读取 Windows 输入', badge: '播放器', active: true },
  ];

  const inputCards = [
    {
      anim: card1In,
      tag: 'MOUSE',
      title: '鼠标白色光标',
      desc: '左键点击拖动进度条 · 按住右键转视角',
      accent: THEME.gold,
      chip: '滚轮 ±5 秒',
    },
    {
      anim: card2In,
      tag: 'GAMEPAD',
      title: '普通 Windows 手柄',
      desc: '左摇杆控光标 · A 确认播放 · B 返回菜单',
      accent: THEME.teal,
      chip: '十字键快进/音量',
    },
    {
      anim: card3In,
      tag: 'KEYBOARD',
      title: '键盘热键直控',
      desc: '空格暂停 · 方向键 ±10 秒 · Esc 开关菜单',
      accent: THEME.coral,
      chip: 'R 归中 / F8 藏面板',
    },
  ];

  return (
    <div
      style={{
        position: 'absolute',
        left: 130,
        top: 170,
        width: 1660,
        height: 780,
        display: 'flex',
        flexDirection: 'column',
        justifyContent: 'space-between',
        fontFamily: THEME.fontFamily,
      }}
    >
      {/* Top schematic dark-slate board (inspired by 接码平台 schematic panel) */}
      <div
        style={{
          opacity: boardIn,
          transform: `translateY(${(1 - boardIn) * 26}px)`,
          backgroundColor: THEME.slateDark,
          borderRadius: 24,
          padding: '34px 42px',
          border: `3px solid ${THEME.ink}`,
          boxShadow: '0 18px 40px rgba(30, 36, 43, 0.16)',
          position: 'relative',
        }}
      >
        <div
          style={{
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            marginBottom: 28,
          }}
        >
          <div style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
            <span
              style={{
                backgroundColor: THEME.gold,
                color: THEME.ink,
                fontSize: 18,
                fontWeight: 900,
                padding: '5px 14px',
                borderRadius: 8,
              }}
            >
              OPENXR PIPELINE
            </span>
            <span style={{ color: '#F5F0E6', fontSize: 30, fontWeight: 800 }}>
              无需配对定位手柄的系统级输入链路
            </span>
          </div>

          {/* Slanted stamp badge */}
          <div
            style={{
              opacity: stampIn,
              transform: `scale(${1.35 - 0.35 * stampIn}) rotate(-4deg)`,
              backgroundColor: THEME.coral,
              color: '#FFFFFF',
              fontSize: 22,
              fontWeight: 900,
              padding: '8px 20px',
              borderRadius: 10,
              border: '2px solid #FFF5F2',
              boxShadow: '0 8px 20px rgba(217, 78, 65, 0.4)',
            }}
          >
            ✓ 零定位手柄直连
          </div>
        </div>

        {/* 4-node horizontal flowchart with animated dashed arrows */}
        <div
          style={{
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            gap: 12,
          }}
        >
          {pipelineNodes.map((node, idx) => {
            const nodeDelay = l0 + idx * 9;
            const nodeSpring = spring({
              frame: frame - nodeDelay,
              fps,
              config: { damping: 14, stiffness: 140 },
            });
            return (
              <React.Fragment key={node.label}>
                <div
                  style={{
                    flex: 1,
                    opacity: nodeSpring,
                    transform: `scale(${0.92 + 0.08 * nodeSpring})`,
                    backgroundColor: node.active ? '#2C3D3B' : THEME.slateMid,
                    border: `2.5px solid ${node.active ? THEME.gold : '#4A5B6E'}`,
                    borderRadius: 16,
                    padding: '20px 22px',
                    position: 'relative',
                  }}
                >
                  <div
                    style={{
                      display: 'inline-block',
                      fontSize: 15,
                      fontWeight: 800,
                      color: node.active ? THEME.ink : '#D8E0E8',
                      backgroundColor: node.active ? THEME.gold : '#415061',
                      padding: '3px 10px',
                      borderRadius: 6,
                      marginBottom: 10,
                    }}
                  >
                    {node.badge}
                  </div>
                  <div style={{ color: '#FFFFFF', fontSize: 25, fontWeight: 800 }}>
                    {node.label}
                  </div>
                  <div style={{ color: '#B4C0CC', fontSize: 18, marginTop: 6 }}>
                    {node.sub}
                  </div>
                </div>

                {idx < pipelineNodes.length - 1 && (
                  <svg width={56} height={32} viewBox="0 0 56 32" style={{ flexShrink: 0 }}>
                    <line
                      x1="2"
                      y1="16"
                      x2="44"
                      y2="16"
                      stroke={THEME.gold}
                      strokeWidth="3.5"
                      strokeDasharray="7 5"
                      strokeDashoffset={dashOffset}
                    />
                    <polygon points="42,9 54,16 42,23" fill={THEME.gold} />
                  </svg>
                )}
              </React.Fragment>
            );
          })}
        </div>
      </div>

      {/* Bottom 3 rounded cards on paper */}
      <div style={{ display: 'flex', gap: 28, marginTop: 32 }}>
        {inputCards.map((card) => (
          <div
            key={card.title}
            style={{
              flex: 1,
              opacity: card.anim,
              transform: `translateY(${(1 - card.anim) * 30}px)`,
              backgroundColor: THEME.paperCard,
              border: `2.5px solid ${THEME.ink}`,
              borderRadius: 22,
              padding: '28px 30px',
              boxShadow: '0 10px 24px rgba(30, 36, 43, 0.08)',
              display: 'flex',
              flexDirection: 'column',
              justifyContent: 'space-between',
              minHeight: 290,
            }}
          >
            <div>
              <div
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  marginBottom: 16,
                }}
              >
                <span
                  style={{
                    fontFamily: THEME.monoFamily,
                    fontSize: 16,
                    fontWeight: 800,
                    color: '#FFFFFF',
                    backgroundColor: card.accent,
                    padding: '4px 12px',
                    borderRadius: 6,
                  }}
                >
                  {card.tag}
                </span>
                <span
                  style={{
                    fontSize: 17,
                    fontWeight: 800,
                    color: THEME.ink,
                    backgroundColor: THEME.goldSoft,
                    border: `1.5px solid ${THEME.paperBorder}`,
                    padding: '4px 12px',
                    borderRadius: 999,
                  }}
                >
                  {card.chip}
                </span>
              </div>
              <div
                style={{
                  fontSize: 32,
                  fontWeight: 900,
                  color: THEME.ink,
                  marginBottom: 12,
                }}
              >
                {card.title}
              </div>
              <div
                style={{
                  fontSize: 22,
                  lineHeight: 1.5,
                  color: THEME.inkMuted,
                  fontWeight: 600,
                }}
              >
                {card.desc}
              </div>
            </div>

            {/* Bottom accent rule */}
            <div
              style={{
                height: 6,
                borderRadius: 999,
                backgroundColor: card.accent,
                width: `${Math.round(interpolate(card.anim, [0, 1], [10, 100]))}%`,
                marginTop: 18,
              }}
            />
          </div>
        ))}
      </div>
    </div>
  );
};
