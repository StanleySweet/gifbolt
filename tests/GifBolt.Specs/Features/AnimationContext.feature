Feature: Native animation context
  The playback state of an animation lives in a native context.

  Scenario: A context needs a loaded player
    Then an animation context cannot be created without a player
    And an animation context cannot be created for an unloaded player

  Scenario: A new context is stopped on frame 0
    Given an animation context for the sample GIF with repeat "Forever"
    Then the animation starts on frame 0 and is not playing
    And the animation repeat count is -1

  Scenario: Start and stop with reset
    Given an animation context for the sample GIF with repeat "Forever"
    When I start the animation
    Then the animation is playing
    When I jump the animation to frame 1
    And I stop the animation with a reset
    Then the animation is not playing
    And the animation is on frame 0

  Scenario: Advancing moves to the next frame
    Given an animation context for the sample GIF with repeat "Forever"
    When I advance the animation with a delay of 20 ms
    Then the advance reports frame 1 and complete is False

  Scenario: Forever wraps around at the last frame
    Given an animation context for the sample GIF with repeat "Forever"
    When I jump the animation to its last frame
    And I advance the animation with a delay of 20 ms
    Then the advance reports frame 0 and complete is False

  Scenario: A finite count completes at the last frame
    Given an animation context for the sample GIF with repeat "Forever"
    When I set the animation repeat count to 0
    And I jump the animation to its last frame
    And I advance the animation with a delay of 20 ms
    Then the advance stays on the last frame and is complete

  Scenario: Repeat count can be changed
    Given an animation context for the sample GIF with repeat "2x"
    Then the animation repeat count is 2
    When I set the animation repeat count to 5
    Then the animation repeat count is 5

  Scenario: Calls on a destroyed context are harmless
    Given an animation context for the sample GIF with repeat "Forever"
    When I destroy the animation context
    Then setting a repeat count on a destroyed context does nothing
