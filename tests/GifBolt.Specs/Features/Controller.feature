Feature: Animation controller base

  Scenario: Play, pause and stop drive the animation context
    Given a controller with the sample GIF loaded
    When I play the controller
    Then the controller is playing
    When I pause the controller
    Then the controller is not playing
    When I play the controller
    And I stop the controller
    Then the controller is not playing

  Scenario: Repeat behavior is forwarded to the context
    Given a controller with the sample GIF loaded
    When I set the controller repeat behavior to "3x"
    Then the controller repeat count is 3

  Scenario: A blank repeat behavior is ignored
    Given a controller with the sample GIF loaded
    When I set the controller repeat behavior to " "
    Then the controller repeat count follows the GIF metadata

  Scenario: The base class records the scaling filter
    Given a controller with the sample GIF loaded
    When I set the controller scaling filter to Lanczos
    Then the scaling filter is Lanczos

  Scenario: A repeat behavior set before the context exists is applied on creation
    Given a controller with the sample GIF loaded but no context yet
    When I set the controller repeat behavior to "3x"
    And I create the controller context
    Then the controller repeat count is 3

  Scenario: Without a request the context loops forever
    Given a controller with the sample GIF loaded but no context yet
    When I create the controller context
    Then the controller repeat count is -1

  Scenario: A tick before the frame delay waits, after it advances
    Given a controller with the sample GIF loaded
    When I play the controller
    Then a tick yields "Wait"
    When I wait longer than the frame delay
    Then a tick yields "Frame"

  Scenario: Without a player nothing happens
    Given a controller without a player
    When I play the controller
    And I pause the controller
    And I stop the controller
    And I set the controller repeat behavior to "3x"
    Then the controller repeat count is 1

  Scenario: Dispose releases the context
    Given a controller with the sample GIF loaded
    When I dispose the controller
    And I play the controller
    Then the controller repeat count is 1

  Scenario: Hiding pauses a playing animation and showing resumes it
    Given a controller with the sample GIF loaded
    When I play the controller
    And I hide the controller
    Then the controller is not playing
    When I show the controller
    Then the controller is playing

  Scenario: Hiding a paused animation does not resume it when shown
    Given a controller with the sample GIF loaded
    When I hide the controller
    And I show the controller
    Then the controller is not playing
