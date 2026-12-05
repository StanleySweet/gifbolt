Feature: A player without a GIF is safe to use

  Background:
    Given a new player

  Scenario Outline: Reads fail without a decoder
    When I read frame 0 as <format>
    Then the read fails

    Examples:
      | format                |
      | RGBA                  |
      | premultiplied BGRA    |

  Scenario: Scaled read fails without a decoder
    When I read frame 0 scaled to 8 by 8 with filter Nearest
    Then the read fails

  Scenario: Queries return neutral values
    Then the frame delay of frame 0 is 0
    And the minimum frame delay is 0 ms
    And the maximum cached frames is 0
    And the backend id is -1
    And the native texture pointer for frame 0 is null

  Scenario: Setters without a decoder do nothing
    When I set the minimum frame delay to 20 ms
    And I set the maximum cached frames to 3
    And I reset the canvas
    Then no error is raised

  Scenario: Loading twice replaces the decoder
    When I load the sample GIF from its path
    And I load the sample GIF from its path
    Then the load succeeds

  Scenario: GPU texture calls return false without a decoder
    Then updating the native texture for frame 0 returns false
    And advancing and rendering a frame returns false
    And the current GPU texture pointer is null
    And the player has no native handle and no transparency

  Scenario: A player can be created with the dummy backend
    Then creating a player with the dummy backend succeeds or reports an error
