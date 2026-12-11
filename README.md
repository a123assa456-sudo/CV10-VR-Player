# CV10 VR Player

Windows 本地 VR 播放器，基于 MIT 许可的 [VR Media Player](https://github.com/silphendio/vr-media-player)。

先通过 NOLO HOME 连接华为 VR Glass，再打开 SteamVR。双击 `Start CV10 VR Player.cmd`，也可以把视频文件拖到启动脚本或播放器窗口。播放器通过当前 OpenXR 运行时输出画面。

本机的 NOLO HOME「我的」列表读取 SteamVR 的应用清单。播放器入口显示在「游戏」分组，由 `portable\LaunchCV10.exe` 启动。Steam 重建应用清单时，手动添加的入口可能需要重新添加。

- 启动时打开宽屏视频库。用「文件夹」切换磁盘或浏览目录，用「全部影片」查看当前目录的视频。封面在本机依次生成并缓存，视频库记住上次浏览的目录。「继续观看」恢复影片、进度和手动设置的投影方式。
- 点击片库顶部的「虚拟桌面」（或按 `F10`）开启 **虚拟超级屏**：在 VR 头显内默认以适合眼镜观看的 **16:9 · 1920×1080 · 150% 字体缩放** 曲面大屏显示桌面，同时电脑实体屏幕自动黑屏防窥（仅在 VR 头显内可见，退出或关闭程序时自动恢复原分辨率、原缩放与亮屏）。进入后播放器窗口让出焦点，直接用实体鼠标和键盘操作电脑；按 `F10` 或 `Ctrl+Alt+M` 打开控制面板随时切换画面比例（16:9 / 16:10 / 21:9 / 4:3 / 原屏）、分辨率、Windows 字体缩放（100%–200%）与屏幕尺寸，`Ctrl+Alt+B` 开关电脑黑屏，`Ctrl+Alt+R` 视角归中，`Ctrl+Alt+=` / `Ctrl+Alt+-` 缩放屏幕，`Ctrl+Alt+H` 退出并恢复原屏。
- 鼠标在头显菜单内显示白色光标。左键选择和拖动进度条，短按右键打开、返回或关闭菜单，按住右键拖动可转动画面。滚轮上滚快退、下滚快进，每格 5 秒，文件窗口内用来滚动列表。
- 普通 Windows 游戏手柄用左摇杆移动光标，A 确认或播放／暂停，B 返回，Start 打开菜单。菜单关闭时，方向键左右快退／快进，上下调音量。
- 电脑上的播放器窗口需在前台。Esc 返回或开关菜单，空格播放／暂停，左／右方向键快退／快进 10 秒，上／下方向键调音量。按 R 或点「视角归中」会同时对齐视频和菜单。打开菜单时会将它放到当前视线正前方，转头后它固定在空间中。
- 播放器进入 SteamVR 画面时会收起系统面板。显示面板后可按 F8 再次收起。启动脚本会从 Windows 的 OpenXR 配置定位 SteamVR。
- 3D 视频从封装元数据或文件名识别「180°」「360°」「左右 3D」「上下 3D」。缺少格式标记时默认平面单目，仍可手动切换。双眼颠倒时点「交换左右眼」。
- 已验证 H.264 MP4。当前打包的解码器也支持 VP8、VP9 和 MPEG-4。HEVC／H.265 需要带该解码器的 FFmpeg 6 共享库。

源码使用 Godot 4.4.1 和 EIRTeam.FFmpeg 的 [1880e50 Windows 构建](https://github.com/EIRTeam/EIRTeam.FFmpeg/releases/tag/autobuild-2024-11-17-16-17)。缩略图和格式识别使用独立的 [FFmpeg 6.1 工具](https://github.com/tqk2811/FFmpegBuild/releases/tag/Release-2026-07-17)，放在 `addons/ffmpeg/tools`。默认 OpenXR 动作表仅用于头显输出，鼠标和普通游戏手柄直接由 Windows 传入，因此无需配对定位手柄或加载其 SteamVR 绑定。原项目的动作表仍在源码中。

## 许可协议与第三方组件声明

- 本项目自研源码及衍生自上游 [VR Media Player](https://github.com/silphendio/vr-media-player) 的部分均遵循 [MIT License](LICENSE)。
- [`thirdparty/huawei_vr_driver/`](thirdparty/huawei_vr_driver/README.md) 中包含第三方闭源驱动及运行时组件（华为 VR Glass / NOLO 相关文件），其著作权与相关权利均归各自原权利人所有，**不适用**本项目的 MIT 开源协议。该部分文件仅作为老旧硬件兼容参考与个人非商业学习交流用途随项目留存，**严禁用于任何商业用途或盈利性分发**。如原权利人认为存在侵权或不适，请通过 Issue 或联系 `a123assa456@icloud.com` 告知，本人将在核实后第一时间移除相关文件。
- `thirdparty/Noto_Sans2/` 字体遵循 SIL Open Font License（见 `thirdparty/Noto_Sans2/OFL.txt`）；`thirdparty/material-symbols/` 图标遵循 Google Material Symbols 许可（Apache 2.0）。

## Upstream VR Media Player
This is a simple video player / image viewer for virtual reality bult with [Godot](https://godotengine.org/).

When no VR device is detected, it still works in "desktop-mode"

Supports most Video-Formats, and images as png, bmp, tga, webp, jpg, or mpo. Gifs are not supported.

VR modes are flat screen, 180°, and 360° (equirectangular or equi-angular cubemap).
3D Videos/Images are supported in side-by-side format bzw top&bottom for 360° videos.
3D mpo images work too. 

## Running from source:

- The project uses Godot 4.3. Make sure to get a compatble version. You can download a standalone binary on the [Godot Website](https://godotengine.org/download)

- Next, get the [EIRTeam.FFmpeg](https://github.com/EIRTeam/EIRTeam.FFmpeg/releases) plugin, and unzip it into the project folder.

- To be able to watch videos with uncommon codecs, download a file with the pattern `ffmpeg-n6...-shared` from [FFmpeg builds](https://github.com/BtbN/FFmpeg-Builds/releases) and copy all `.dll` or `.so` files into the `addons/ffmpeg/linux64/` or `addons/ffmpeg/win64/` folder. Overwrite existing files. Note that this doesn't seem to work with v1.1 of the plugin. v1.0.4 should work.

- To run the application, start Godot, import the project and click `run`.

To reate a standalone executable, follow this [Exporting projects](https://docs.godotengine.org/en/stable/tutorials/export/exporting_projects.html) Tutorial. 

Binary distribution coming soon...

## Screenshot
![Screenshot](screenshot.png)

## Controls:

- Mouse:
  - right click to open/close the menu
  - middle click, or hold left button to look around (desktop-mode only)
  - wheel to change volume

- Keyboard:
  - ASDW to move the camera around (for flat projection only)
  - Space to pause video
  - Left or Right to skip forward or backward 10 seconds for video
  - Left or Right to load next/previous image in current folder
  - Up or Down to control volume

- VR Controller (either hand):
  - `B` to open/close menu
  - when menu is closed:
    - trigger to pause video
    - joystick left or right to skip forward or backward 10 seconds for video
    - joystick left or right to load next/previous image in current folder
    - joystick up or down to control volume
  - when menu is open:
  - trigger or `A` to click on menu
  - joystick up or down to scroll
