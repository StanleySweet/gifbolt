Feature: Writing only the part of a frame that changed

  A bitmap that shows frame n - 1 only needs the pixels that differ in frame n. Patching it must
  give exactly the pixels of a full redraw of every frame, for every disposal method.

  Scenario Outline: <gif> GIF patched frame by frame equals a full redraw, three loops
    Given the <gif> GIF and its full frames
    When a bitmap is patched with the changed part of every frame, three loops
    Then the bitmap equals the full frame after every step

    Examples:
      | gif                    |
      | sample                 |
      | large                  |
      | disposal_transparent   |
      | disposal_opaque        |

  Scenario: Frames decoded ahead as patches give the same bitmap
    Given the large GIF and its full frames
    When a bitmap is patched with frames decoded ahead, two loops
    Then the bitmap equals the full frame after every step

  Scenario: A patch is only handed out to a bitmap that shows the frame before it
    Given the large GIF and its full frames
    When frame 4 is requested ahead as a patch of frame 3
    Then asking for frame 4 for a bitmap showing frame 1 gets nothing
    And asking for frame 4 for a bitmap showing frame 3 gets a smaller part of the canvas
