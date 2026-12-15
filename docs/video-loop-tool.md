# Video loop tool

A Windows desktop tool that turns an MP4 clip into a short, smoothly looping, web-sized video for a website
background.

- Load an MP4 and preview it in a player with a timeline.
- Set a start and an end point by dragging markers, to pick a clip of about 10 seconds.
- Smooth the loop point: crossfade (the default, no visible seam) or fade to black and back in.
- Export a small, web-ready file: silent, at most 1080p, compressed hard. Aim for under about 5 MB.
- Use **ffmpeg** to do the cutting, fading and compression.

## How it was built

Starting from these notes and an empty WPF app, the whole app came from three instructions to Claude Code:

1. "yesterday a markdown file was created around creating an mp4edit desktop app. can you find it"
2. "yes, copy it into mp4edit. I have the shell of an app in the solution in the mp4edit folder. Please build the
   app."
3. "yes, install ffmpeg, but can you also include an option to have the sound on the cropped mp4 file?"
