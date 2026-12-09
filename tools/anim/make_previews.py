"""Preview videos of the clips make_clips.py rendered (ffmpeg on PATH).

    python make_previews.py <clips_dir> <out_dir>

For each <clips_dir>/<clip>_preview/NNNN.png: <out_dir>/<clip>.mp4 (H.264, 30 fps, the clip played three times, the
frame number and time burnt in) and <out_dir>/<clip>.gif (20 fps, 400 px, looping). Cycles (walks, runs, strafes) loop
seamlessly: their last frame, the first moved on a stride, is dropped.
"""
import os, subprocess, sys

CYCLES = {'cwe_strafe_run_right', 'cwe_strafe_run_left'} |     {f'cwe_limp_{k}{s}' for k in ('walk_forward', 'walk_severe', 'run') for s in ('', '_right')} |     {f'cwe_{g}_forward{h}' for g in ('jog', 'sprint') for h in ('', '_onehand', '_shield', '_twohand', '_ranged')} |     {f'cwe_{g}_lean_{d}{h}' for g in ('jog', 'sprint') for d in ('left', 'right') for h in ('', '_onehand', '_shield', '_twohand', '_ranged')}
src, out = sys.argv[1], sys.argv[2]
os.makedirs(out, exist_ok=True)
for d in sorted(os.listdir(src)):
    if not d.endswith('_preview'):
        continue
    clip = d[:-len('_preview')]
    frames = sorted(f for f in os.listdir(os.path.join(src, d)) if f.endswith('.png'))
    n = len(frames) - (1 if clip in CYCLES else 0)
    pattern = os.path.join(src, d, '%04d.png')
    label = (f"drawtext=fontfile='C\\:/Windows/Fonts/arial.ttf':text='{clip}  %{{eif\\:mod(n\\,{n})\\:d}}/{n - 1}  30 fps':x=12:y=12:fontsize=18:fontcolor=white:"
             "box=1:boxcolor=black@0.45:boxborderw=6")
    subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-framerate', '30', '-stream_loop', '2', '-i', pattern,
                    '-frames:v', str(n * 3), '-vf', label, '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '20',
                    os.path.join(out, clip + '.mp4')], check=True)
    subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-framerate', '30', '-i', pattern, '-frames:v', str(n),
                    '-vf', 'fps=20,scale=400:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=64[p];[b][p]paletteuse',
                    '-loop', '0', os.path.join(out, clip + '.gif')], check=True)
    print(clip, n, 'frames ->', clip + '.mp4,', clip + '.gif')
