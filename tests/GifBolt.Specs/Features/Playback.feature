Feature: Playback state of a player

  Background:
    Given a player with the sample GIF loaded

  Scenario: Play and pause
    When I play the player
    Then the player is playing
    When I pause the player
    Then the player is not playing

  Scenario: Stop rewinds to the first frame
    Given the player is on frame 1
    When I play the player
    And I stop the player
    Then the player is not playing
    And the current frame is 0

  Scenario: Reset canvas and backend query do not fail
    When I reset the canvas
    Then the backend id can be read

  Scenario: Dispose is idempotent
    When I dispose the player twice
    Then no error is raised

  Scenario: Prefetching can be enabled before loading
    Given a new player with prefetching enabled
    When I load the sample GIF from its path
    And I set the current frame to 0
    Then the load succeeds

  Scenario: The native texture pointer can be queried
    When I query the native texture pointer for frame 0
    Then no error is raised

  Scenario: Transparency and native handle can be queried
    Then the player reports a native handle
    And the transparency flag can be read

  Scenario: GPU texture calls are safe on the CPU backend
    When I update the native texture for frame 0
    And I advance and render a frame
    And I read the current GPU texture pointer
    Then no error is raised

  Scenario: A frame index wraps when updating the texture
    When I update the native texture for frame -1
    Then no error is raised

  Scenario: The cache is clamped to the configured upper bound
    Given a new player with cache bounds 1 and 2
    When I load the sample GIF from its path
    Then the maximum cached frames is between 1 and 2

  Scenario: The cache uses the minimum when the percentage is zero
    Given a new player with cache percentage 0 and bounds 3 and 9
    When I load the sample GIF from its path
    Then the maximum cached frames is 3

  Scenario: The cache follows the percentage inside the bounds
    Given a new player with cache percentage 0.5 and bounds 1 and 100
    When I load the sample GIF from its path
    Then the maximum cached frames is half the frame count rounded
