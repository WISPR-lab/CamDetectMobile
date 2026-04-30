# CamDetectMobile

CamDetectMobile is a Unity-based mobile AR project for guiding a user through an indoor experiment and recording the user's motion. The current `main` branch is the asynchronous app version: the phone uses AR to track movement, presents timed action prompts, and logs the user's trajectory(upload to google drive) without a direct hardware link to the networking device.

This Unity project currently contains:

- AR room scanning and room-bound estimation
- A simple 2D room overlay for visualizing the experiment space
- Timed experiment/action prompting
- User motion tracking from the phone's AR camera pose
- CSV export/upload of recorded movement data

## Branch variants

- `main`: asynchronous app version that guides the user's motion and records motion with AR
- `Android+ESP32`: synchronized version where the Android phone connects directly to an ESP32 over serial, receives networking data, and runs the algorithms locally on the phone
- `Android+ESP32+RemoteServer`: synchronized version that offloads the algorithms from the phone to a remote server
- `Android+RPi&localServer`: replaces the ESP32 with a Raspberry Pi and offloads the algorithms to the Pi/local server side

## Notes

- Unity version: `2022.3.37f1`

## Packages Usage

- Niantic Spatial SDK for Unity: https://www.nianticspatial.com/docs/nsdk/?platform=unity
- Unity Google Drive: https://github.com/elringus/unity-google-drive
