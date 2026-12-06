Feature: Frames read out of order
  A frame read after later frames must hold the same pixels as a fresh decode of that frame,
  without the caller resetting the canvas.

  Scenario Outline: <gif> GIF, frame <frame> after decoding every frame in order
    Given the <gif> GIF and its freshly decoded frames
    When every frame is decoded in order on one player
    And frame <frame> is read again
    Then the frame read equals the fresh decode of frame <frame>

    Examples:
      | gif    | frame |
      | sample | 0     |
      | large  | 0     |
      | large  | 5     |
      | large  | 12    |

  Scenario: Backward seeks on the large GIF
    Given the large GIF and its freshly decoded frames
    When frames 9, 2, 7, 0, 3 are read in this order on one player
    Then each frame read equals the fresh decode of that frame

  Scenario: Frames evicted from the cache are decoded again correctly
    Given the large GIF and its freshly decoded frames
    When the frame cache holds 2 frames and every frame is read in order, then in reverse
    Then each frame read equals the fresh decode of that frame

  Scenario: The default frame cache keeps pixels identical over several loops
    Given the large GIF and its freshly decoded frames
    When the default frame cache is used and every frame is read in order three times
    Then the default frame cache holds 2 frames
    And each frame read equals the fresh decode of that frame
