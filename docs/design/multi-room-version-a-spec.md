# Multi-Room Version A UI Reference

## Purpose

This image defines the visual direction, not the exact runtime implementation.
The study protocol defines the required workflow.

## Visual direction

- Light background
- White elevated cards
- Blue-violet primary accent
- Rounded but restrained corners
- Clear top progress indicator
- Persistent bottom primary-action area where appropriate
- Spacious research-study interface
- Strong distinction between setup, active action, waiting, transit, and
  completion states
- Portrait Android layout
- Accessible contrast and readable text
- Avoid decorative complexity that interferes with participant instructions

## Action methods

- AR + Button
- NFC Tag
- QR Code

## Do not include

- Unaided search
- Flashlight
- Generic phone-camera detection
- Features not present in the study protocol

## Implementation stage

This stage is UI-only. Hardware, BLE, Raspberry Pi communication, detection,
timers, NFC, QR, and AR behavior must use mock adapters.

## Dynamic-space refinement

- The participant chooses 1–20 spaces by default; the maximum is inspector-configurable.
- Setup step 3 contains serialized Space Count, Registration, and Space Review screens.
- Default names and stable IDs are `space1` / `space_01`, `space2` / `space_02`, and so on.
- Roles, relationship pairs, ROI rows, groups, and live copy bind to the configured collection.
- Repeated ROI rows come from `DynamicSpaceRow.prefab`; major screens remain serialized.
- Changing the count after dependent setup exists requires confirmation and resets that dependent state.
