Feature: Reading frames
  Frames are returned as pixel buffers sized width x height x 4.

  Background:
    Given a player with the sample GIF loaded

  Scenario: RGBA pixels of the first frame
    When I read frame 0 as RGBA
    Then the read succeeds
    And the buffer holds width x height x 4 bytes

  Scenario: Premultiplied BGRA pixels of the first frame
    When I read frame 0 as premultiplied BGRA
    Then the read succeeds
    And the buffer holds width x height x 4 bytes

  Scenario Outline: Frame index out of range
    When I read frame <index> as RGBA
    Then the read fails

    Examples:
      | index |
      | -1    |
      | 100000 |

  Scenario Outline: Scaled frame with each filter
    When I read frame 0 scaled to 32 by 24 with filter <filter>
    Then the read succeeds
    And the scaled buffer matches its reported size

    Examples:
      | filter   |
      | Nearest  |
      | Bilinear |
      | Bicubic  |
      | Lanczos  |

  Scenario: Frame delay is positive
    Then every frame delay is at least 1 ms

  Scenario: Minimum frame delay is applied
    When I set the minimum frame delay to 50 ms
    Then the minimum frame delay is 50 ms
    And every frame delay is at least 50 ms

  Scenario: Cache size can be set
    When I set the maximum cached frames to 7
    Then the maximum cached frames is 7
